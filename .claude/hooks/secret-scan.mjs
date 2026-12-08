#!/usr/bin/env node
// Scans staged changes for secrets and private files. Run by .githooks/pre-commit.
// Exit 0 = clean, 1 = blocked. Add `secret-scan:allow` on a line to allow a known false positive.
import { execFileSync } from 'node:child_process';

const git = (...args) => execFileSync('git', args, { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });

const BLOCKED_PATHS = [
  [/^Private\//, 'Private/ folder (interview material, never public)'],
  [/(^|\/)\.env(\.(?!example$)[^/]+)?$/, '.env file'],
  [/\.(pem|pfx|p12|key|keystore|jks)$/i, 'key or certificate file'],
  [/(^|\/)id_(rsa|dsa|ecdsa|ed25519)(\.pub)?$/, 'SSH key'],
  [/(^|\/)appsettings\.(Development|Local)\.json$/i, 'local appsettings (use user-secrets)'],
];

const RULES = [
  ['Anthropic API key', /sk-ant-[A-Za-z0-9_-]{20,}/],
  ['OpenAI-style API key', /\bsk-(?!ant-)(proj-)?[A-Za-z0-9_-]{20,}/],
  ['GitHub token', /\b(gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,})/],
  ['AWS access key', /\b(AKIA|ASIA)[A-Z0-9]{16}\b/],
  ['Google API key', /\bAIza[0-9A-Za-z_-]{35}\b/],
  ['Slack token', /\bxox[abprs]-[A-Za-z0-9-]{10,}/],
  ['Stripe live key', /\b[sr]k_live_[A-Za-z0-9]{20,}/],
  ['Private key block', /-----BEGIN [A-Z ]*PRIVATE KEY-----/],
  ['JWT', /\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}/],
  ['Azure storage key', /AccountKey=[A-Za-z0-9+/=]{40,}/],
  ['Connection string password', /\b(Password|Pwd)\s*=\s*(?!\{|\$|<)[^;"'\s]{4,}/i],
  ['Hard-coded credential', /\b(api[_-]?key|secret|client[_-]?secret|passw(or)?d|access[_-]?token|auth[_-]?token)["']?\s*[:=]\s*["'](?!\$\{|<|your|changeme|example|xxx|placeholder)[^"'\s]{12,}["']/i],
  ['UK mobile number', /(?<!\d)(\+44\s?7\d{3}|07\d{3})\s?\d{3}\s?\d{3}(?!\d)/],
];

const mask = (s) => (s.length <= 8 ? '****' : `${s.slice(0, 4)}…${s.slice(-2)}`);
const hits = [];

let files = [];
try {
  files = git('diff', '--cached', '--name-only', '--diff-filter=ACMR', '-z').split('\0').filter(Boolean);
} catch (e) {
  console.error(`secret-scan: could not read staged files: ${e.message}`);
  process.exit(1);
}

for (const f of files) {
  for (const [re, why] of BLOCKED_PATHS) if (re.test(f)) hits.push(`${f}: blocked path (${why})`);
}

const diff = git('diff', '--cached', '-U0', '--no-color', '--no-ext-diff', '--diff-filter=ACMR');
let file = null;
let line = 0;
for (const raw of diff.split('\n')) {
  if (raw.startsWith('+++ ')) { file = raw.slice(4).replace(/^b\//, ''); continue; }
  const hunk = raw.match(/^@@ -\d+(?:,\d+)? \+(\d+)/);
  if (hunk) { line = Number(hunk[1]); continue; }
  if (!file || !raw.startsWith('+')) continue;
  const text = raw.slice(1);
  if (!text.includes('secret-scan:allow')) {
    for (const [name, re] of RULES) {
      const m = text.match(re);
      if (m) hits.push(`${file}:${line}: ${name} (${mask(m[0])})`);
    }
  }
  line++;
}

if (hits.length) {
  console.error('secret-scan: commit blocked. Possible secrets or private files are staged:');
  for (const h of hits) console.error(`  - ${h}`);
  console.error('Unstage them, move secrets to user-secrets or env vars, or add `secret-scan:allow` to a line that is a confirmed false positive.');
  process.exit(1);
}
process.exit(0);
