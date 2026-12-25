#!/usr/bin/env python3
"""Fixes, where the compiler points, the mistakes the converter can not see: string lengths, ref/out arguments,
.Value of what is not a Nullable. Run it until it finds nothing: fixerr.py <project folder> [file name...]"""
import re
import subprocess
import sys

project, only = sys.argv[1], sys.argv[2:]
for turn in range(8):
    out = subprocess.run(['tools/dotnet3.sh', 'build', project, '-m:3', '--nologo', '-v', 'q', '-clp:NoSummary'], capture_output=True, text=True).stdout
    errors = sorted(set(re.findall(r'(?m)^\s*(/[^(\n]+\.cs)\((\d+),(\d+)\): error (CS\d+): (.*?)(?: \[|$)', out)),
                    key=lambda e: (e[0], -int(e[1]), -int(e[2])))
    files, done = {}, 0
    for path, line, column, code, text in errors:
        if only and path.split('/')[-1] not in only:
            continue
        lines = files.setdefault(path, open(path, encoding='utf-8').read().split('\n'))
        at, c = int(line) - 1, int(column) - 1
        s = old = lines[at]
        m = re.search(r"Argument \d+ must be passed with the '(ref|out)' keyword", text)
        if m and not re.match(r'(ref|out) ', s[c:]):
            s = s[:c] + m.group(1) + ' ' + s[c:]
        elif 'may not be passed with the' in text:
            s = s[:c] + re.sub(r'^(ref|out|in) ', '', s[c:]) if re.match(r'(ref|out|in) ', s[c:]) else \
                s[:max(0, c - 4)] + re.sub(r'(ref|out|in) $', '', s[max(0, c - 4):c]) + s[c:]
        elif "'method group'" in text or 'method group' in text:
            i = s.find('.Count', max(0, c - 6))
            if i >= 0 and s[i + 6:i + 7] != '(':
                s = s[:i] + '.Length' + s[i + 6:]
        elif code == 'CS1061' and re.search(r"does not contain a definition for '(Value|Get)'", text):
            s = s[:c - 1] + re.sub(r'^\.(Value|Get\(\))', '', s[c - 1:])
        elif code == 'CS1955':  # a property, not a method
            s = s[:c] + re.sub(r'^(\w+)\(\)', r'\1', s[c:])
        elif code == 'CS1061' and "'Reserve'" in text and re.match(r'\s*[\w.\[\]]+\.Reserve\(.*\);\s*$', s):
            s = ''
        if s != old:
            lines[at] = s
            done += 1
    for path, lines in files.items():
        open(path, 'w', encoding='utf-8').write('\n'.join(lines))
    print(f'{len(errors)} errors, {done} fixed')
    if not done:
        break
