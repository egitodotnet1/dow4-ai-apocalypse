"""Convert a Dawn of War 1 model (.whm, e.g. from Ultimate Apocalypse) into DoW4 ModKit .mkmesh files.

    python -I whm2mkm.py <in.whm> <out_dir> [--split] [options]

Conventions (measured against the AstraMilitarumUA pack, which was converted from the same UA
models -- see tools/mkm_read.py):
  * positions: DoW1 model space copied as-is (x, y, z), Y up, model faces +Z, 1 DoW1 unit = 1 unit
  * triangle indices: same order as the .whm (no winding flip)
  * uv: (u, 1 - v)
  * one submesh per material, materials in order of first use, vertices of each slice-group
    compacted to the vertices that group references (sorted by original index)
  * skinned slices are posed with frame 0 of an idle animation (pack used idle_01 for the
    earthshaker; --pose / --no-pose to change), rigid slices follow their table bone
  * slice visibility from animation visibility tracks (vis_base, or the .whe default state);
    duplicate slice names keep the first copy; 'placeholder' and scaffolding/construction slices
    are dropped
  * textures: <material>__albedo.png = top mip of the .rsh diffuse (RGBA, as stored);
    <material>__mask.png = .wtp layers 0/1/2 (primary/secondary/trim) as R/G/B;
    <material>__wtp_aux.png = .wtp layers 3/4/5 (weapon/eyes/dirt) as R/G/B
  * material flags: bit0 AlphaBlend, bit1 SourcePaint

--split writes one mesh per moving part. Moving bones are the bones that the aim_* animations
actually rotate. Every slice goes to the nearest moving ancestor of its dominant bone:
  <base>                  slices with no moving ancestor          (model coordinates)
  <bone>                  top-level part incl. its child parts    (relative to the bone's pivot)
  <bone>_only             top-level part without its child parts  (relative to the bone's pivot)
  <child bone>            nested part (e.g. barrel pitch)         (in the parent part's frame)
Pivot = the bone's world position in the posed model, printed in model coordinates (what
ModKit's turretPivot wants; ModKit places the turret mesh at turretPivot inside the hull).
"""
import argparse
import fnmatch
import json
import os
import re
import sys
sys.dont_write_bytecode = True  # keep tools/ free of __pycache__

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from whm_read import WhmModel, quat_to_mat  # noqa: E402
from mkm_read import write_mkmesh  # noqa: E402
from whm_tex import read_rsh, read_wtp, load_texture  # noqa: E402

try:
    from whm_whe import WheFile  # noqa: E402
except Exception:  # pragma: no cover
    WheFile = None


# ----------------------------------------------------------------------------- helpers
def log(*a):
    print(*a)
    sys.stdout.flush()


def find_ci(path):
    """Case-insensitive file lookup (Windows is case-insensitive anyway; keeps it portable)."""
    if os.path.exists(path):
        return path
    d, f = os.path.split(path)
    if not os.path.isdir(d):
        return None
    fl = f.lower()
    for x in os.listdir(d):
        if x.lower() == fl:
            return os.path.join(d, x)
    return None


def data_root_of(path):
    p = os.path.abspath(path).replace('\\', '/')
    m = re.search(r'^(.*?/data)/art/', p, re.I)
    return m.group(1) if m else os.path.dirname(p)


def sanitize(name):
    return re.sub(r'[^A-Za-z0-9_.-]+', '_', name)


def rot_angle(q0, q1):
    d = abs(float(np.dot(q0 / np.linalg.norm(q0), q1 / np.linalg.norm(q1))))
    return np.degrees(2 * np.arccos(min(1.0, d)))


# ----------------------------------------------------------------------------- model logic
def moving_aim_bones(m):
    """{bone index: (anim name, kind)} for bones that an aim_* animation really rotates/moves."""
    out = {}
    for a in m.anims:
        al = a.lower()
        if not al.startswith('aim'):
            continue
        kind = 'yaw' if 'horiz' in al or 'horz' in al else ('pitch' if 'vert' in al else 'aim')
        for bn in m.bones:
            pk, rk = m.anim_data[a]['bones'].get(bn.name.lower(), (np.zeros((0, 4)), np.zeros((0, 5))))
            moved = False
            if len(rk) >= 2:
                moved = max(rot_angle(rk[0, 1:5], k[1:5]) for k in rk[1:]) > 1.0
            if not moved and len(pk) >= 2:
                moved = float(np.abs(pk[1:, 1:4] - pk[0, 1:4]).max()) > 1e-3
            if moved and bn.idx not in out:
                out[bn.idx] = (a, kind)
    return out


def aim_axis(m, bone_idx, anim):
    """World-space rotation axis of an aim animation for a bone (unit vector)."""
    ws = [m.posed_world(anim, t) for t in (0.0, 0.25, 0.5)]
    r0 = ws[0][bone_idx][:3, :3]
    best = None
    for w in ws[1:]:
        r = w[bone_idx][:3, :3] @ r0.T
        ang = np.arccos(np.clip((np.trace(r) - 1) / 2, -1, 1))
        if ang < 1e-3:
            continue
        ax = np.array([r[2, 1] - r[1, 2], r[0, 2] - r[2, 0], r[1, 0] - r[0, 1]])
        if np.linalg.norm(ax) < 1e-6:  # 180 degrees: take eigenvector of eigenvalue 1
            vals, vecs = np.linalg.eig(r)
            ax = np.real(vecs[:, np.argmin(np.abs(vals - 1))])
        best = ax / np.linalg.norm(ax)
        break
    return best


def pick_visibility(m, whe, vis_arg):
    """Return (set of visible slice names, description)."""
    names = [s.name for s in m.slices]
    if vis_arg:
        anims = []
        for a in vis_arg:
            real = m.find_anim(a)
            if not real:
                raise SystemExit('--vis: no animation named %r (have: %s)' % (a, ', '.join(m.anims)))
            anims.append(real)
        how = 'union of --vis ' + ', '.join(anims)
    else:
        anims = []
        vb = m.find_anim('vis_base')
        if vb:
            anims = [vb]; how = 'vis_base'
        elif whe is not None:
            vis, _pose, res = whe.default_state(m.anims)
            # also look at every 'vis' action reached by default
            for act, mots in res.items():
                if 'vis' in act.lower():
                    for mo in mots:
                        for a in whe.motion_anims(mo, m.anims):
                            if a not in vis:
                                vis.append(a)
            anims = [a for a in vis if m.anim_data.get(a, {}).get('vis')]
            how = '.whe default state -> ' + (', '.join(anims) if anims else 'nothing')
        if not anims:
            for cand in ('build_placement', 'buid_placement'):
                a = m.find_anim(cand)
                if a:
                    anims = [a]; how = a
                    break
        if not anims:
            return set(names), 'all slices (no visibility animation found)'
    visible = set()
    for a in anims:
        for k, v in m.visible_slices(a).items():
            if v is None or v:
                visible.add(k)
    return visible, how


def pick_pose(m, pose_arg, no_pose):
    if no_pose:
        return None, 0.0, 'skeleton (bind) pose'
    if pose_arg:
        name, _, t = pose_arg.partition('@')
        real = m.find_anim(name)
        if not real:
            raise SystemExit('--pose: no animation named %r' % name)
        return real, float(t or 0.0), '%s @ t=%s' % (real, t or '0')
    for a in m.anims:
        if a.lower().startswith('idle'):
            return a, 0.0, '%s @ t=0 (first idle animation)' % a
    return None, 0.0, 'skeleton (bind) pose (no idle animation)'


# ----------------------------------------------------------------------------- textures
class TextureBank:
    def __init__(self, roots, fallbacks, out_dir, alpha_rule, write_aux=True):
        self.roots, self.fallbacks, self.out_dir = roots, fallbacks, out_dir
        self.alpha_rule, self.write_aux = alpha_rule, write_aux
        self.done = {}
        self.notes = []

    def _find(self, texpath, exts):
        for root in self.roots:
            for ext in exts:
                p = find_ci(os.path.join(root, texpath.replace('\\', '/') + ext))
                if p:
                    return p
        return None

    def _fallback(self, mat, suffix):
        for d in self.fallbacks:
            p = find_ci(os.path.join(d, '%s__%s.png' % (mat, suffix)))
            if p:
                return p
        return None

    def material(self, mat, texpath):
        """Write the PNGs for one material, return dict(name, albedo, mask, flags-without-sourcepaint)."""
        if mat in self.done:
            return self.done[mat]
        info = dict(name=mat, albedo='', mask='', flags=0, src='')
        alb_path = os.path.join(self.out_dir, mat + '__albedo.png')
        src = self._find(texpath, ['.rsh', '.dds', '.tga', '.png'])
        img = None
        if src:
            try:
                img = load_texture(src)
                info['src'] = os.path.relpath(src, self.roots[0]) if self.roots else src
            except Exception as e:
                self.notes.append('%s: cannot decode %s (%s)' % (mat, src, e))
        if img is None:
            fb = self._fallback(mat, 'albedo')
            if fb:
                img = Image.open(fb).convert('RGBA')
                info['src'] = 'FALLBACK ' + fb
                self.notes.append('%s: texture %s not in the source data, albedo taken from %s' % (mat, texpath, fb))
            else:
                self.notes.append('%s: texture %s NOT FOUND, no albedo written' % (mat, texpath))
        if img is not None:
            img.save(alb_path)
            info['albedo'] = os.path.basename(alb_path)
            a = np.asarray(img)[..., 3]
            if self.alpha_rule == 'pack':
                blend = bool(a.min() < 255)
            elif self.alpha_rule == 'auto':
                blend = bool((a < 128).mean() > 0.001)
            else:
                blend = False
            info['flags'] |= 1 if blend else 0
            info['alpha'] = (int(a.min()), int(a.max()))
        # team colour
        wtp = None
        for suffix in ('_default.wtp', '.wtp'):
            wtp = self._find(texpath, [suffix])
            if wtp:
                break
        if wtp:
            try:
                t = read_wtp(wtp)
                w, h = t['size']
                L = t['layers']
                z = np.zeros((h, w), np.uint8)
                mask = np.dstack([L.get(0, z), L.get(1, z), L.get(2, z)])
                if img is not None and img.size != (w, h):
                    self.notes.append('%s: wtp %dx%d resized to albedo %dx%d' % (mat, w, h, img.size[0], img.size[1]))
                    mask = np.asarray(Image.fromarray(mask).resize(img.size, Image.BILINEAR))
                Image.fromarray(mask, 'RGB').save(os.path.join(self.out_dir, mat + '__mask.png'))
                info['mask'] = mat + '__mask.png'
                if self.write_aux:
                    aux = np.dstack([L.get(3, z), L.get(4, z), L.get(5, z)])
                    if img is not None and img.size != (w, h):
                        aux = np.asarray(Image.fromarray(aux).resize(img.size, Image.BILINEAR))
                    Image.fromarray(aux, 'RGB').save(os.path.join(self.out_dir, mat + '__wtp_aux.png'))
                info['wtp'] = os.path.relpath(wtp, self.roots[0]) if self.roots else wtp
            except Exception as e:
                self.notes.append('%s: cannot read %s (%s)' % (mat, wtp, e))
        else:
            fb = self._fallback(mat, 'mask')
            if fb:
                Image.open(fb).convert('RGB').save(os.path.join(self.out_dir, mat + '__mask.png'))
                info['mask'] = mat + '__mask.png'
                self.notes.append('%s: no .wtp in the source data, mask taken from %s' % (mat, fb))
                fa = self._fallback(mat, 'wtp_aux')
                if fa and self.write_aux:
                    Image.open(fa).convert('RGB').save(os.path.join(self.out_dir, mat + '__wtp_aux.png'))
        self.done[mat] = info
        return info


# ----------------------------------------------------------------------------- geometry
class Piece:
    """One slice-group, posed and compacted, ready to merge."""
    def __init__(self, slice_name, mat, pos, nrm, uv, tri):
        self.slice, self.mat, self.pos, self.nrm, self.uv, self.tri = slice_name, mat, pos, nrm, uv, tri


def smooth_normals(pos, tri, fallback):
    """Area-weighted vertex normals from the triangles (no welding: split vertices stay split).
    This is what the pack's converter did (verified on earthshaker_platform)."""
    fn = np.cross(pos[tri[:, 1]] - pos[tri[:, 0]], pos[tri[:, 2]] - pos[tri[:, 0]])
    vn = np.zeros_like(pos)
    for k in range(3):
        np.add.at(vn, tri[:, k], fn)
    ln = np.linalg.norm(vn, axis=1, keepdims=True)
    return np.where(ln > 1e-20, vn / np.maximum(ln, 1e-30), fallback)


def build_pieces(m, slices, W, mat_of_texture, normals='smooth'):
    pieces = []
    for s in slices:
        pos, nrm = m.skin_slice(s, W)
        uv = np.c_[s.uv[:, 0], 1.0 - s.uv[:, 1]]
        for g in s.groups:
            tri = g['idx']
            if len(tri) == 0:
                continue
            used = np.unique(tri)
            remap = np.full(len(s.pos), -1, np.int64)
            remap[used] = np.arange(len(used))
            p, n, t = pos[used], nrm[used], remap[tri]
            if normals == 'smooth':
                n = smooth_normals(p, t, n)
            pieces.append(Piece(s.name, mat_of_texture(g['texture']), p, n, uv[used], t))
    return pieces


def merge(pieces, materials_order, offset=None):
    """Group pieces per material (order of first use) -> (materials list, submeshes list)."""
    subs = []
    mats = []
    for mat in materials_order:
        ps = [p for p in pieces if p.mat == mat]
        if not ps:
            continue
        P, N, U, I = [], [], [], []
        base = 0
        for p in ps:
            P.append(p.pos); N.append(p.nrm); U.append(p.uv); I.append(p.tri.ravel() + base)
            base += len(p.pos)
        pos = np.concatenate(P)
        if offset is not None:
            pos = pos - offset
        mats.append(mat)
        subs.append(dict(material=len(mats) - 1, pos=pos, nrm=np.concatenate(N), uv=np.concatenate(U),
                         idx=np.concatenate(I).astype(np.uint32)))
    return mats, subs


def write_mesh(path, mats, subs, matinfo, source_paint):
    mlist = []
    for name in mats:
        mi = matinfo[name]
        fl = mi['flags'] | (2 if source_paint else 0)
        mlist.append(dict(name=name, albedo=mi['albedo'], mask=mi['mask'], flags=fl))
    write_mkmesh(path, mlist, subs)
    allp = np.concatenate([s['pos'] for s in subs]) if subs else np.zeros((1, 3))
    return allp.min(0), allp.max(0), sum(len(s['pos']) for s in subs), sum(len(s['idx']) // 3 for s in subs)


# ----------------------------------------------------------------------------- main
def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split('\n\n')[0])
    ap.add_argument('whm')
    ap.add_argument('out_dir')
    ap.add_argument('--split', action='store_true', help='also write one mesh per moving part')
    ap.add_argument('--name', help='output base name (default: whm file name)')
    ap.add_argument('--vis', help='comma list of animations whose visibility tracks pick the slices (union)')
    ap.add_argument('--pose', help='animation[@t] to pose skinned slices (t normalised 0..1)')
    ap.add_argument('--no-pose', action='store_true', help='use the skeleton (bind) pose')
    ap.add_argument('--include', default='', help='comma list of slice-name globs to force in')
    ap.add_argument('--exclude', default='', help='comma list of slice-name globs to drop')
    ap.add_argument('--keep-construction', action='store_true', help='keep placeholder/scaffolding/construction slices')
    ap.add_argument('--keep-duplicates', action='store_true', help='keep every copy of duplicated slice names')
    ap.add_argument('--tex-root', action='append', default=[], help='extra data roots to search textures in')
    ap.add_argument('--tex-fallback', action='append', default=[], help='folders with ready <mat>__albedo.png etc.')
    ap.add_argument('--alpha-rule', choices=['auto', 'pack', 'off'], default='auto',
                    help='AlphaBlend flag: auto = real transparency only; pack = any alpha<255 (pack behaviour)')
    ap.add_argument('--source-paint', action='store_true', help='set the SourcePaint flag on every material')
    ap.add_argument('--normals', choices=['smooth', 'source'], default='smooth',
                    help='smooth = recompute area-weighted normals from the posed triangles (pack behaviour); '
                         'source = the .whm normals, skinned')
    ap.add_argument('--no-aux', action='store_true', help='do not write __wtp_aux.png')
    ap.add_argument('--abs-parts', action='store_true', help='write split parts in model coordinates')
    ap.add_argument('--base-name', help='file name for the base part (default <name>__base)')
    ap.add_argument('--part-name', action='append', default=[], help='BONE=NAME file name for a part')
    ap.add_argument('--no-full', action='store_true', help='with --split, skip the full <name>.mkmesh')
    ap.add_argument('--skip-base', action='store_true', help='with --split, do not write the base part (weapon variants)')
    args = ap.parse_args(argv)

    m = WhmModel(args.whm)
    if m.problems:
        log('WARNING parse problems:', m.problems)
    name = args.name or os.path.splitext(os.path.basename(args.whm))[0]
    os.makedirs(args.out_dir, exist_ok=True)
    whe = None
    whe_path = find_ci(os.path.splitext(args.whm)[0] + '.whe')
    if whe_path and WheFile is not None:
        try:
            whe = WheFile(whe_path)
        except Exception as e:
            log('note: cannot read %s: %s' % (whe_path, e))

    # ---- slice selection
    visible, vis_how = pick_visibility(m, whe, [v.strip() for v in args.vis.split(',')] if args.vis else None)
    inc = [p.strip() for p in args.include.split(',') if p.strip()]
    exc = [p.strip() for p in args.exclude.split(',') if p.strip()]
    chosen, seen, dropped = [], set(), []
    for s in m.slices:
        why = None
        if s.name in seen and not args.keep_duplicates:
            why = 'duplicate name'
        elif any(fnmatch.fnmatch(s.name.lower(), p.lower()) for p in inc):
            why = None
        elif s.name not in visible:
            why = 'hidden'
        elif any(fnmatch.fnmatch(s.name.lower(), p.lower()) for p in exc):
            why = 'excluded'
        elif not args.keep_construction and (s.name.lower().startswith('placeholder') or any(
                re.search(r'scaffold|construction', g['texture'], re.I) for g in s.groups)):
            why = 'construction/placeholder'
        seen.add(s.name)
        if why:
            dropped.append((s.name, why))
        else:
            chosen.append(s)
    if not chosen:
        raise SystemExit('no slices selected')

    # ---- pose
    pose_anim, pose_t, pose_how = pick_pose(m, args.pose, args.no_pose)
    W = m.posed_world(pose_anim, pose_t)

    # ---- materials
    roots = [data_root_of(args.whm)] + args.tex_root
    bank = TextureBank(roots, args.tex_fallback, args.out_dir, args.alpha_rule, not args.no_aux)
    tex_to_mat, used_names = {}, set()

    def mat_of_texture(tex):
        key = tex.lower()
        if key not in tex_to_mat:
            texpath = m.textures.get(tex, tex)
            base = sanitize(os.path.basename(texpath.replace('\\', '/')) or 'material')
            nm, k = base, 2
            while nm.lower() in used_names:
                nm = '%s_%d' % (base, k); k += 1
            used_names.add(nm.lower())
            tex_to_mat[key] = (nm, texpath)
        return tex_to_mat[key][0]

    pieces = build_pieces(m, chosen, W, mat_of_texture, args.normals)
    mat_order = []
    for p in pieces:
        if p.mat not in mat_order:
            mat_order.append(p.mat)
    matinfo = {}
    for key, (nm, texpath) in tex_to_mat.items():
        matinfo[nm] = bank.material(nm, texpath)

    log('== %s' % args.whm)
    log('slices used (%d): %s' % (len(chosen), ', '.join(s.name for s in chosen)))
    log('slices dropped (%d): %s' % (len(dropped), ', '.join('%s[%s]' % d for d in dropped)))
    log('visibility: %s' % vis_how)
    log('pose: %s' % pose_how)
    log('normals: %s' % args.normals)
    summary = dict(source=os.path.abspath(args.whm), name=name, visibility=vis_how, pose=pose_how, normals=args.normals,
                   slices=[s.name for s in chosen], dropped=dropped, materials=[], files={}, parts=[])
    for nm in mat_order:
        mi = matinfo[nm]
        log('  material %-34s albedo=%s mask=%s flags=%d src=%s alpha=%s' % (
            nm, bool(mi['albedo']), bool(mi['mask']), mi['flags'] | (2 if args.source_paint else 0), mi['src'], mi.get('alpha')))
        summary['materials'].append(dict(name=nm, flags=mi['flags'] | (2 if args.source_paint else 0),
                                         albedo=mi['albedo'], mask=mi['mask'], src=mi['src'], wtp=mi.get('wtp', '')))
    for n in bank.notes:
        log('  NOTE ' + n)
    summary['notes'] = list(bank.notes)

    if not (args.split and args.no_full):
        mats, subs = merge(pieces, mat_order)
        out = os.path.join(args.out_dir, name + '.mkmesh')
        lo, hi, nv, nt = write_mesh(out, mats, subs, matinfo, args.source_paint)
        log('wrote %s  verts=%d tris=%d bbox min=%s max=%s' % (out, nv, nt, np.round(lo, 4).tolist(), np.round(hi, 4).tolist()))
        summary['files'][name] = dict(path=out, verts=nv, tris=nt, bbox=[lo.tolist(), hi.tolist()])

    if args.split:
        do_split(m, args, name, chosen, W, pose_anim, pose_t, pieces, mat_order, matinfo, summary)

    with open(os.path.join(args.out_dir, name + '.convert.json'), 'w') as f:
        json.dump(summary, f, indent=1, default=lambda o: o.tolist() if hasattr(o, 'tolist') else str(o))
    return summary


def do_split(m, args, name, chosen, W, pose_anim, pose_t, pieces, mat_order, matinfo, summary):
    aim = moving_aim_bones(m)
    names = {}
    for pn in args.part_name:
        b, _, n = pn.partition('=')
        names[b.strip().lower()] = n.strip()
    if not aim:
        log('split: no aim-animated bones found; nothing to split')
        return

    def moving_chain(bi):
        """moving bones from bi up to the root (nearest first)"""
        out = []
        guard = 0
        while bi is not None and 0 <= bi < len(m.bones) and guard < 512:
            if bi in aim:
                out.append(bi)
            p = m.bones[bi].parent
            bi = p if p >= 0 else None
            guard += 1
        return out

    slice_chain = {}
    for s in chosen:
        b = m.slice_bone(s)
        slice_chain[s.name] = moving_chain(b) if b is not None else []
    used_bones = sorted({c for ch in slice_chain.values() for c in ch}, key=lambda i: m._depth(i))
    parent_part = {}
    for b in used_bones:
        ch = moving_chain(m.bones[b].parent if m.bones[b].parent >= 0 else None)
        parent_part[b] = ch[0] if ch else None
    top = [b for b in used_bones if parent_part[b] is None]

    def fname(b):
        return names.get(m.bones[b].name.lower(), sanitize(m.bones[b].name))

    pivots = {b: W[b][:3, 3].copy() for b in used_bones}
    base_name = args.base_name or (name + '__base')

    def emit(fn, sel, offset, role, bone=None, extra=None):
        ps = [p for p in pieces if p.slice in sel]
        if not ps:
            return None
        mats, subs = merge(ps, mat_order, offset)
        out = os.path.join(args.out_dir, fn + '.mkmesh')
        lo, hi, nv, nt = write_mesh(out, mats, subs, matinfo, args.source_paint)
        rec = dict(file=out, role=role, verts=nv, tris=nt, bbox=[lo.tolist(), hi.tolist()],
                   slices=sorted(sel, key=[s.name for s in chosen].index))
        if bone is not None:
            rec['bone'] = m.bones[bone].name
        if extra:
            rec.update(extra)
        summary['parts'].append(rec)
        log('  part %-28s %-9s verts=%6d tris=%6d bbox min=%s max=%s' % (
            fn, role, nv, nt, np.round(lo, 3).tolist(), np.round(hi, 3).tolist()))
        return rec

    log('split: moving bones %s' % ', '.join('%s(%s:%s)' % (m.bones[b].name, aim[b][0], aim[b][1]) for b in sorted(aim)))
    base_sel = {s for s, ch in slice_chain.items() if not ch}
    if not args.skip_base:
        emit(base_name, base_sel, None, 'base')
    for b in top:
        piv = pivots[b]
        anim, kind = aim[b]
        ax = aim_axis(m, b, anim)
        incl = {s for s, ch in slice_chain.items() if b in ch}
        excl = {s for s, ch in slice_chain.items() if ch and ch[0] == b}
        off = None if args.abs_parts else piv
        extra = dict(pivot=piv.tolist(), kind=kind, anim=anim, axis=None if ax is None else ax.tolist(),
                     coords='model' if args.abs_parts else 'relative to pivot')
        emit(fname(b), incl, off, 'part', b, extra)
        log('    PIVOT %-26s [%.4f, %.4f, %.4f]  (%s, %s, axis %s)  <- turretPivot' % (
            m.bones[b].name, piv[0], piv[1], piv[2], kind, anim, None if ax is None else np.round(ax, 3).tolist()))
        kids = [c for c in used_bones if parent_part[c] == b]
        if kids and excl and excl != incl:
            emit(fname(b) + '_only', excl, off, 'part-only', b, dict(extra))
        # nested parts (any depth) expressed in this top-level part's frame
        stack = list(kids)
        while stack:
            c = stack.pop(0)
            cp = pivots[c]
            canim, ckind = aim[c]
            cax = aim_axis(m, c, canim)
            csel = {s for s, ch in slice_chain.items() if c in ch}
            rel = cp - piv
            cextra = dict(pivot=cp.tolist(), pivot_in_parent=rel.tolist(), parent=m.bones[b].name, kind=ckind,
                          anim=canim, axis=None if cax is None else cax.tolist(),
                          coords='model' if args.abs_parts else 'parent part frame (relative to parent pivot)')
            if csel == incl:
                # the child bone carries all of the parent's geometry: no separate file, just report it
                cextra['same_geometry_as'] = fname(b)
                summary['parts'].append(dict(role='child (no file: same geometry as %s)' % fname(b),
                                             bone=m.bones[c].name, **cextra))
                log('    (%s carries the same geometry as %s: no separate file)' % (m.bones[c].name, fname(b)))
            else:
                emit(fname(c), csel, off, 'child', c, cextra)
            log('    PIVOT %-26s [%.4f, %.4f, %.4f] model, [%.4f, %.4f, %.4f] in %s frame (%s, axis %s)' % (
                m.bones[c].name, cp[0], cp[1], cp[2], rel[0], rel[1], rel[2], fname(b), ckind,
                None if cax is None else np.round(cax, 3).tolist()))
            stack.extend(x for x in used_bones if parent_part[x] == c)


if __name__ == '__main__':
    main()
