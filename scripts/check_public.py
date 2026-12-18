"""Check tracked files for accidental credentials and local production data."""
from pathlib import Path
import re
import subprocess

root = Path(__file__).resolve().parents[1]
files = subprocess.check_output(['git', 'ls-files'], cwd=root, text=True).splitlines()
patterns = [
    r'sk-(?:proj-)?[A-Za-z0-9_-]{20,}',
    r'gh[pousr]_[A-Za-z0-9]{20,}',
    r'github_pat_[A-Za-z0-9_]{20,}',
    r'AKIA[A-Z0-9]{16}',
    r'-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----',
    r'''(?i)(?:client_secret|api_key|access_token|refresh_token)\s*[:=]\s*["'][A-Za-z0-9_-]{24,}''',
]
findings = []
for name in files:
    path = root / name
    if re.search(r'(?i)(?:^|/)(?:dados|data|artifacts|\.venv|bin|obj)/|\.(?:dat|pfx|pem|db|sqlite)$', name):
        findings.append(name)
    if path.suffix.lower() in ('.png', '.jpg', '.ico'):
        continue
    try:
        text = path.read_text(encoding='utf-8-sig')
    except UnicodeDecodeError:
        text = path.read_text(encoding='latin-1')
    for line_number, line in enumerate(text.splitlines(), 1):
        if any(re.search(pattern, line) for pattern in patterns):
            findings.append(f'{name}:{line_number}')
print(f'{len(files)} arquivos rastreados; {len(findings)} ocorrencias suspeitas.')
for finding in findings:
    print(finding)  # Never prints possible secret values.
raise SystemExit(bool(findings))
