#!/usr/bin/env python3
"""Prints the licences of everything a published folder bundles: third-party-notices.py <folder>"""
import glob, json, os, re, sys

MIT = """Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the
following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial
portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT
LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO
EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE
USE OR OTHER DEALINGS IN THE SOFTWARE."""
# Packages whose metadata has no licence name of its own.
MIT_BY_URL = {"Pfim"}

folder = sys.argv[1]
nuget = os.environ.get("NUGET_PACKAGES", os.path.expanduser("~/.nuget/packages"))
packages = {}
for deps in glob.glob(os.path.join(folder, "*.deps.json")):
    for key, library in json.load(open(deps))["libraries"].items():
        name, version = key.split("/")
        if library["type"] == "package":
            packages[name] = version
        elif library["type"] == "runtimepack":
            packages[name.replace("runtimepack.", "")] = version

read = lambda path: open(path, encoding="utf-8-sig", errors="replace").read().strip()
for name, version in sorted(packages.items()):
    home = os.path.join(nuget, name.lower(), version)
    spec = "".join(map(read, glob.glob(os.path.join(home, "*.nuspec"))))
    field = lambda tag: (re.findall(rf"<{tag}[^>]*>([^<]*)</{tag}>", spec) or [""])[0]
    files = [f for f in sorted(os.listdir(home)) if re.search("licen[sc]e|notice", f, re.I)]
    print("=" * 100, f"{name} {version}   {field('projectUrl')}", field("copyright"), sep="\n")
    if files:
        for file in files:
            print("-" * 100, read(os.path.join(home, file)), sep="\n")
    elif field("license") == "MIT" or name in MIT_BY_URL:
        print(f"By {field('authors')}. MIT licence:", "", MIT, sep="\n")
    else:
        sys.exit(f"no licence found for {name} {version}")
    print()
