# Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"""List, download or verify a published AIA asset. No game, GitHub CLI or account required."""
import argparse
import os
import time
import tempfile
from urllib.error import HTTPError
from http.client import IncompleteRead
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import shutil
import ssl
import sys
from urllib.request import Request, urlopen
import zipfile

HERE=Path(__file__).resolve().parent
CHUNK=1024**2
INVALID=re.compile(r'(?i)[<>:"|?*\\\x00-\x1f]|(?:^|/)(?:\.git|\.ssh|aux|prn|con|nul|com[0-9]|lpt[0-9])(?:/|[.]|$)|(?:[.]| )(/|$)')


def check(value,reason):
    if not value:
        raise ValueError(reason)


def safe_member(name):
    return (name and not name.startswith("/") and PurePosixPath(name).as_posix()==name
            and not INVALID.search(name) and not {"",".",".."}.intersection(name.split("/")))


def checksum(path,entry):
    check(path.is_file() and not path.is_symlink(),f"Expected a regular file at {path}")
    check(path.stat().st_size==entry["bytes"],f"Wrong byte count for {path}")
    with path.open("rb") as stream:
        check(hashlib.file_digest(stream,"sha256").hexdigest()==entry["sha256"],f"SHA-256 mismatch for {path}")


def read_verified(entry,out):
    stamp=hashlib.sha256()
    count=0
    for attempt in range(5):
        headers={"User-Agent":"AIA-release-verifier","Accept-Encoding":"identity"}
        if count:
            headers["Range"]=f"bytes={count}-"
        try:
            with urlopen(Request(entry["url"],headers=headers),timeout=120,
                         context=ssl.create_default_context()) as response:
                check(response.geturl().startswith("https://"),"Insecure redirect")
                code=response.getcode()
                if code==206:
                    expect="bytes %d-%d/%d"%(count,entry["bytes"]-1,entry["bytes"])
                    check(response.headers.get("Content-Range")==expect,"Mismatched download range")
                else:
                    check(code==200,"Unexpected response")
                    if count:
                        count=0
                        out.seek(0)
                        out.truncate()
                        stamp=hashlib.sha256()
                while chunk:=response.read(CHUNK):
                    count+=len(chunk)
                    check(count<=entry["bytes"],"Download exceeds published size")
                    stamp.update(chunk)
                    out.write(chunk)
                if count<entry["bytes"]:
                    raise ConnectionError("Incomplete download")
                check(stamp.hexdigest()==entry["sha256"],"Download verification failed")
                return
        except (OSError,IncompleteRead) as exc:
            if attempt==4 or (isinstance(exc,HTTPError) and exc.code not in (408,429,500,502,503,504)):
                raise
            print("Retrying",entry["name"],"at byte",count,file=sys.stderr,flush=True)
            time.sleep(1+2*attempt)


def fetch(entry,folder):
    path=folder/entry["name"]
    check(not path.is_symlink(),"Unexpected download symlink")
    if path.exists():
        checksum(path,entry)
        return path
    folder.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(dir=folder,prefix=".aia-download-")as tmp:
        part=Path(tmp)/"payload"
        with part.open("xb")as out:
            read_verified(entry,out)
        check(not path.exists()and not path.is_symlink(),"Download destination changed")
        # Publish only verified bytes. Link creation also protects a concurrent downloader.
        try:
            os.link(part,path)
        except FileExistsError:
            checksum(path,entry)
        except OSError:
            try:
                handle=path.open("xb")
            except FileExistsError:
                checksum(path,entry)
            else:
                try:
                    with handle,part.open("rb")as src:
                        shutil.copyfileobj(src,handle,CHUNK)
                    checksum(path,entry)
                except BaseException:
                    path.unlink(missing_ok=True)
                    raise
    return path


def extract_checked(path,entry,destination):
    checksum(path,entry)
    check(not destination.exists() and not destination.is_symlink(),f"Choose a fresh directory for {destination}")
    with zipfile.ZipFile(path) as archive:
        files=archive.infolist()
        check(len(files)==entry["members"],"Member count differs")
        check(sum(m.file_size for m in files)==entry["unpackedBytes"],"Unpacked size differs")
        seen=set()
        for m in files:
            check(safe_member(m.filename) and not m.is_dir(),f"Unexpected entry {m.filename}")
            check(m.filename.casefold() not in seen,"Duplicate filename")
            seen.add(m.filename.casefold())
            check((m.external_attr>>16)&0o170000 in (0,0o100000),"Unexpected member type")
            check(not m.flag_bits&1,"Encrypted member")
        destination.mkdir(parents=True,exist_ok=False)
        root=destination.resolve()
        for m in files:
            dest=root/m.filename
            dest.parent.mkdir(parents=True,exist_ok=True)
            check(dest.resolve().is_relative_to(root) and not dest.is_symlink(),"Destination escapes output folder")
            with archive.open(m) as src,dest.open("xb") as out:
                shutil.copyfileobj(src,out,CHUNK)
            check(dest.stat().st_size==m.file_size,"Truncated extraction")
    print("Extracted to",destination)


def entries():
    data=json.loads((HERE/"manifests/downloads.json").read_text(encoding="utf-8"))
    check(data["repo"] in ("dow4-ai-apocalypse","dow4-aia-eldar","dow4-aia-tyranids"),"Unknown project")
    check(re.fullmatch(r"[\w.-]+",data["tag"]) and data["tag"] not in (".",".."),"Invalid version")
    base="https://github.com/egitodotnet1/"+data["repo"]+"/releases/download/"+data["tag"]+"/"
    items={}
    for entry in data["files"]:
        name=entry["name"]
        check(re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]*[.]zip",name) and name not in items,name)
        check(entry["url"]==base+name and re.fullmatch(r"[0-9a-f]{64}",entry["sha256"]),name)
        check(all(type(entry[k])is int and entry[k]>0 for k in ("bytes","members","unpackedBytes")),name)
        items[name]=entry
    return items


def groups(index):
    result={"main":[],"all":list(index)}
    for name in index:
        category=name.split("-")[1].lower()
        if category!="studio":
            result["main"].append(name)
        result.setdefault(category,[]).append(name)
        if category in ("models","materials","units","audio","workshop"):
            key=name[4:-4].rsplit("-",1)[0].lower()
            result.setdefault(key,[]).append(name)
    return result


def main():
    args=argparse.ArgumentParser(description=__doc__)
    args.add_argument("archive",nargs="?",help="Exact filename shown by the list")
    args.add_argument("--group",help="List or act on a group. Run --groups to see the names.")
    args.add_argument("--groups",action="store_true",help="Show available groups and their sizes")
    args.add_argument("--folder",type=Path,default=HERE/"Downloads",help="Local ZIP directory")
    mode=args.add_mutually_exclusive_group()
    mode.add_argument("--download",action="store_true",help="Fetch missing ZIPs and check SHA-256")
    mode.add_argument("--verify",action="store_true",help="Verify files in --folder offline")
    args.add_argument("--extract",type=Path,help="Unpack one verified ZIP into a new directory")
    opts=args.parse_args()
    index=entries()
    by_group=groups(index)
    if opts.groups:
        if opts.archive or opts.group or opts.download or opts.verify or opts.extract:
            args.error("--groups only lists groups")
        for label,names in sorted(by_group.items()):
            size=sum(index[n]["bytes"] for n in names)
            print(f"{label:28} {len(names):3} files   {size:>16,} bytes")
        return
    if opts.archive and opts.group:
        args.error("Select one archive or one group")
    if opts.archive and opts.archive not in index:
        args.error("Unknown archive. Run without arguments to list all files.")
    if opts.group and opts.group not in by_group:
        args.error("Unknown group. Run --groups to list groups.")
    if opts.extract and not opts.archive:
        args.error("Select one archive for extraction. Each ZIP has its own README.")
    if not (opts.archive or opts.group) and (opts.verify or opts.download):
        args.error("Name an archive or group first")
    names=[opts.archive] if opts.archive else by_group[opts.group or "all"]
    if not (opts.download or opts.verify or opts.extract or opts.archive):
        for name in names:
            v=index[name]
            print(f"{name}   {v['bytes']/1e6:,.1f} MB   {v['description']}")
        return
    for name in names:
        entry=index[name]
        if opts.download:
            p=fetch(entry,opts.folder)
        else:
            p=opts.folder/name
            checksum(p,entry)
        print("Verified",p,entry["sha256"],flush=True)
        if opts.extract:
            extract_checked(p,entry,opts.extract)


if __name__=="__main__":
    try:
        main()
    except (ValueError,OSError,IncompleteRead,zipfile.BadZipFile) as error:
        sys.exit(str(error))
