#!/usr/bin/env python3
"""Repository checks for JBS Contracts: CSV and JSON files are well formed, and links and backticked file paths in Markdown
point at files that exist. Generated and local folders (bin/, obj/, node_modules/, test output) are skipped.

The old Enterprise Contract Platform's checks are in git history (tag legacy-ecp-final).
Usage: python3 -I tools/check-repo.py [repo-root]"""
import csv, json, os, re, sys

ROOT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')
os.chdir(ROOT)
problems = []
EXCLUDED = {'.git', 'bin', 'obj', 'TestResults', 'coverage', 'node_modules', 'publish', '__pycache__', 'artifacts', 'dist',
            'test-results', 'playwright-report'}
files = []
for d, ds, fs in os.walk('.'):
    ds[:] = [x for x in ds if x not in EXCLUDED]
    files += [os.path.normpath(os.path.join(d, f)) for f in fs]

# CSV: every row has as many columns as the header.
for p in (f for f in files if f.endswith('.csv')):
    with open(p, encoding='utf-8-sig', newline='') as f:
        rows = list(csv.reader(f))
    for i, r in enumerate(rows[1:], 2):
        if rows and len(r) != len(rows[0]):
            problems.append(f'CSV {p}:{i} has {len(r)} columns; the header has {len(rows[0])}')

# JSON: parses.
for p in (f for f in files if f.endswith('.json')):
    try:
        json.load(open(p, encoding='utf-8-sig'))
    except Exception as e:
        problems.append(f'JSON {p}: {e}')

# Markdown: relative links and backticked repository paths exist.
names = {os.path.basename(f) for f in files}
for p in (f for f in files if f.endswith('.md')):
    text = open(p, encoding='utf-8').read()
    base = os.path.dirname(p)
    for m in re.finditer(r'\[[^\]]*\]\(([^)#\s]+)(#[^)]*)?\)', text):
        target = m.group(1)
        if target.startswith(('http', 'mailto')): continue
        if not os.path.exists(os.path.normpath(os.path.join(base, target))):
            problems.append(f'LINK {p}: {target}')
    for m in re.finditer(r'`([^`\n]+)`', text):
        t = m.group(1).strip()
        # Only things that look like repository paths: a folder and a file, no placeholders, URLs, routes or Windows paths.
        if not re.fullmatch(r'[A-Za-z0-9_.\-/]+', t) or '/' not in t or t.startswith(('/', 'http')): continue
        if not re.search(r'\.(md|csv|json|yml|yaml|py|ps1|cs|ts|tsx|cjs|sql|env)$', t): continue
        if any(os.path.exists(c) for c in (t, os.path.join(base, t))): continue
        if os.path.basename(t) in names and t.count('/') == 0: continue
        problems.append(f'PATH {p}: `{t}`')

for x in problems:
    print(x)
print(f"checked: {sum(f.endswith('.md') for f in files)} md, {sum(f.endswith('.csv') for f in files)} csv, {sum(f.endswith('.json') for f in files)} json")
print('ALL CHECKS PASSED' if not problems else f'{len(problems)} PROBLEM(S)')
sys.exit(1 if problems else 0)
