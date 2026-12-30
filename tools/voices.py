# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""Verify a converted unit bank, search its events or export one selected response. Python 3.10+."""
import argparse
import csv
import hashlib
import io
from pathlib import Path
import struct

HERE=Path(__file__).resolve().parent.parent
BANKS={
    "Chaos": {
        "audio": "AIA/GameAssets/plugins/AIA.Chaos/Audio/chaos.pcm",
        "bankHash": "46ded6ae8c3e81af70c85a55b35a6c9f17db7ff9bd0196aa3aaa6bb3dab09ec7",
        "bytes": 1041294336,
        "clipHash": "dcda23abe3a827970b4964de6021b7c3c99b6b6b90b2c27bb11295accdd8a943",
        "clips": "Workshop/Audio/Chaos/Clips.tsv",
        "roleHash": "edeea9b10fa1187d6f0455bd013a2ef14ab83c43c00a97fd7dbb33595e75e0df",
        "roles": "Workshop/Audio/Chaos/Events.tsv",
        "route": "AIA/GameAssets/plugins/AIA.Chaos/Audio/events.tsv",
        "routeHash": "aea2ce0c9d43e88a99661f8aa04a02431ab10d776e9812e18b5496ccc2596215"
    },
    "Guard": {
        "audio": "AIA/GameAssets/aiaguardaudio/guard.pcm",
        "bankHash": "168c5c04f045aa814c2e659b215f4eb12d22dd585590a3fa6830bf85990ff027",
        "bytes": 359795488,
        "clipHash": "8b2c9966e8f7a5935477a80b0e90a3df4c537ac24269826523eeec46a54c4adf",
        "clips": "Workshop/Audio/Guard/Clips.tsv",
        "roleHash": "b4c91ea96f23d9cdec5437db1c2f22016a66a0c84e1ac2c38dbca68e305a82d0",
        "roles": "Workshop/Audio/Guard/Events.tsv",
        "route": "AIA/GameAssets/aiaguardaudio/events.tsv",
        "routeHash": "512cd91318887653592e96c9108accb67e7eb7aa3689a8b9eda0fdfe9ab3da5b"
    },
    "Legion": {
        "audio": "AIA/GameAssets/plugins/AIA.Chaos/Legion/Responses.pcm",
        "bankHash": "5a68757be21d01aea4b996b3e5a95a270ffb998fdc55530ca20a26745344f73d",
        "bytes": 118315546,
        "clipHash": "e11829ef1b6b75027d6cb159433f8420d8b5227cce1170f14bf769acd874859c",
        "clips": "Workshop/Audio/Legion/Clips.tsv",
        "roleHash": "38f8fae17df96813dd8ff12e4bf1ad97343596e36858f56419345c3cc4bef7ba",
        "roles": "Workshop/Audio/Legion/Events.tsv",
        "route": "AIA/GameAssets/plugins/AIA.Chaos/Legion/Responses.bin",
        "routeHash": "8f2048263ad46faf88bca6707724036b855385f4e5778f11be443b4c2768dc3d"
    }
}

def check(value,message):
    if not value:raise ValueError(message)

def verified(root,name,sha):
    path=root/name
    check(path.is_file()and not path.is_symlink()and path.resolve().is_relative_to(root),name+" is missing or outside this folder")
    raw=path.read_bytes()
    check(hashlib.sha256(raw).hexdigest()==sha,"Changed index "+name)
    return list(csv.DictReader(io.StringIO(raw.decode("utf-8")),delimiter="\t"))

def entries(meta,root=HERE):
    data=verified(root,meta["clips"],meta["clipHash"])
    uses=verified(root,meta["roles"],meta["roleHash"])
    lookup={};end=0
    for row in data:
        key=row["sha256"]
        offset,n,ch,hz=(int(row[k])for k in ("offset","frames","channels","rate"))
        check(offset==end and hz in (22050,44100)and ch in (1,2)and 1<=n<=60*hz and key not in lookup,"Invalid range")
        lookup[key]=(offset,n*ch*2,ch,hz)
        end+=n*ch*2
    check(end==meta["bytes"]and set(lookup)=={r["sha256"]for r in uses},"Incomplete clip index")
    return lookup,uses

def audio(meta,root=HERE):
    path=root/meta["audio"]
    check(path.is_file()and not path.is_symlink()and path.resolve().is_relative_to(root)and path.stat().st_size==meta["bytes"],"Missing or incomplete PCM")
    return path

def verify(meta,root=HERE):
    lookup,events=entries(meta,root)
    allbytes=hashlib.sha256()
    with audio(meta,root).open("rb")as f:
        for key,(offset,size,ch,hz)in lookup.items():
            check(f.tell()==offset,"Audio range mismatch")
            raw=f.read(size)
            check(len(raw)==size and hashlib.sha256(raw).hexdigest()==key,"Audio clip mismatch")
            allbytes.update(raw)
        check(not f.read(1)and allbytes.hexdigest()==meta["bankHash"],"Unindexed audio bytes")
    f=root/meta["route"]
    check(f.is_file()and not f.is_symlink()and f.resolve().is_relative_to(root)and hashlib.sha256(f.read_bytes()).hexdigest()==meta["routeHash"],"Runtime event table mismatch")
    print("Verified",len(lookup),"unique clips and",len(events),"event assignments")

def wave(meta,lookup,sha,root=HERE):
    off,size,ch,hz=lookup[sha]
    with audio(meta,root).open("rb") as f:
        f.seek(off)
        raw=f.read(size)
    check(len(raw)==size and hashlib.sha256(raw).hexdigest()==sha,"Clip mismatch")
    head=struct.pack("<4sI4s4sIHHIIHH4sI",b"RIFF",36+size,b"WAVE",b"fmt ",16,1,ch,hz,2*hz*ch,2*ch,16,b"data",size)
    return head+raw

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("bank",choices=BANKS)
    group=parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--verify",action="store_true")
    group.add_argument("--find",metavar="TERM",help="Find events by unit ID, speaker name or action")
    group.add_argument("--clip",metavar="HASH",help="Use a unique SHA-256 prefix from --find")
    parser.add_argument("--out",type=Path,help="New WAV file for the selected clip")
    a=parser.parse_args()
    meta=BANKS[a.bank]
    if a.verify:
        check(a.out is None,"Use --out with --clip")
        verify(meta)
        return
    lookup,events=entries(meta)
    if a.find is not None:
        check(a.out is None,"Use --out with --clip")
        for row in events:
            if a.find.lower()in (row["speaker"]+" "+row["event"]).lower():
                print(row["speaker"],row["event"],row["sha256"][:16],sep="\t")
        return
    check(a.out and a.out.suffix.lower()==".wav","Choose a new --out file with a .wav extension")
    matches=[h for h in lookup if h.startswith(a.clip.lower())]
    check(len(a.clip)>=12 and len(matches)==1,"Please supply a unique clip prefix of 12 or more characters")
    data=wave(meta,lookup,matches[0])
    with a.out.open("xb")as f:f.write(data)
    print("Wrote",a.out,len(data),"bytes")
if __name__=="__main__":main()
