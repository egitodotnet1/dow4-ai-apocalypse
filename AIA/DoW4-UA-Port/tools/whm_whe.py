"""Read the motion/action tree of a DoW1 .whe file and work out the model's default state.

DATAACTS v1 layout (measured):
  int32 nActions
  per action: str name,
              int32 nMotions, nMotions * entry,     (entries point at MTON motions)
              int32 nSubActions, nSubActions * entry (entries point at other actions)
  entry: str target, int32 type, [str condition if type in (0, 1)]
         type 0 = if <cond>, 1 = else-if <cond>, 2 = else, 3 = always (and keep going)
DATAMTON v4 chunk name = motion name; its payload strings name the animations it plays.

Usage: python -I whm_whe.py <file.whe> [<file.whm>]   (prints actions and the default state)
"""
import re
import struct
import sys
sys.dont_write_bytecode = True  # keep tools/ free of __pycache__
import os

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from whm_chunks import read_chunky, walk  # noqa: E402


def _rstr(b, o):
    (n,) = struct.unpack_from('<i', b, o)
    if n < 0 or n > 4096:
        raise ValueError('bad string length %d at %d' % (n, o))
    return b[o + 4:o + 4 + n].split(b'\0')[0].decode('latin-1'), o + 4 + n


def _entries(b, o):
    (n,) = struct.unpack_from('<i', b, o); o += 4
    out = []
    for _ in range(n):
        tgt, o = _rstr(b, o)
        (typ,) = struct.unpack_from('<i', b, o); o += 4
        cond = None
        if typ in (0, 1):
            cond, o = _rstr(b, o)
        out.append((tgt, typ, cond))
    return out, o


class WheFile:
    def __init__(self, path):
        self.path = path
        self.b, self.tree = read_chunky(path)
        self.actions = {}   # name -> (motions[], subactions[])
        self.motions = {}   # name -> payload strings
        self.problems = []
        for n in walk(self.tree):
            key = n['type'] + n['id']
            if key == 'DATAACTS':
                try:
                    self._parse_acts(n)
                except Exception as e:
                    self.problems.append('ACTS: %s' % e)
            elif key == 'DATAMTON':
                seg = self.b[n['off']:n['end']]
                self.motions[n['name']] = [s.decode('latin-1') for s in re.findall(rb'[\x20-\x7e]{2,}', seg)]

    def _parse_acts(self, n):
        b = self.b; o = n['off']
        (cnt,) = struct.unpack_from('<i', b, o); o += 4
        for _ in range(cnt):
            name, o = _rstr(b, o)
            mots, o = _entries(b, o)
            subs, o = _entries(b, o)
            self.actions[name] = (mots, subs)

    @staticmethod
    def _choose(entries, true_conds):
        """Entries chosen when exactly the conditions in true_conds hold."""
        picked = []
        chain_done = False
        for tgt, typ, cond in entries:
            c = (cond or '').strip()
            if typ == 3:
                picked.append(tgt); chain_done = False
            elif typ == 0:
                chain_done = c in true_conds
                if chain_done:
                    picked.append(tgt)
            elif typ == 1:
                if not chain_done and c in true_conds:
                    picked.append(tgt); chain_done = True
            elif typ == 2:
                if not chain_done:
                    picked.append(tgt)
                chain_done = False
        return picked

    def resolve(self, action='default', true_conds=(), _depth=0):
        """Return {action_name: [motion names]} reached from `action` with the given conditions true."""
        out = {}
        if action not in self.actions or _depth > 20:
            return out
        mots, subs = self.actions[action]
        out[action] = self._choose(mots, set(true_conds))
        for sub in self._choose(subs, set(true_conds)):
            for k, v in self.resolve(sub, true_conds, _depth + 1).items():
                out.setdefault(k, v)
        return out

    def motion_anims(self, motion, anim_names):
        """Animation names (from anim_names) referenced by a motion."""
        low = {a.lower(): a for a in anim_names}
        out = []
        for s in self.motions.get(motion, []):
            a = low.get(s.lower())
            if a and a not in out:
                out.append(a)
        return out

    def default_state(self, anim_names, true_conds=()):
        """(visibility_anims, pose_anim) for the default action with no upgrades/conditions."""
        res = self.resolve('default', true_conds)
        vis = []
        for act, mots in res.items():
            if 'visib' in act.lower():
                for m in mots:
                    for a in self.motion_anims(m, anim_names):
                        if a not in vis:
                            vis.append(a)
        pose = None
        # idle-ish action reached by default (else-branch of weapon/idle chains)
        for act, mots in res.items():
            if 'idle' in act.lower() or any('idle' in m.lower() for m in mots):
                for m in mots:
                    an = self.motion_anims(m, anim_names)
                    if an:
                        pose = an[0]
                        break
            if pose:
                break
        return vis, pose, res


if __name__ == '__main__':
    w = WheFile(sys.argv[1])
    anims = []
    if len(sys.argv) > 2:
        from whm_read import WhmModel
        anims = WhmModel(sys.argv[2]).anims
    for name, (mots, subs) in w.actions.items():
        print('ACTION %-36s motions=%s subactions=%s' % (name, mots, subs))
    for p in w.problems:
        print('PROBLEM', p)
    if anims:
        vis, pose, res = w.default_state(anims)
        print('DEFAULT reached:', res)
        print('DEFAULT visibility anims:', vis)
        print('DEFAULT idle pose anim:', pose)
