#!/usr/bin/env node
// Scans changes for secrets and private files.
//   staged changes (default; run by .githooks/pre-commit)
//   --range <base>...<head>   (run by CI on pull requests, so commits made without the hook are still scanned)
// Exit 0 = clean, 1 = blocked. Add `secret-scan:allow` on a line to allow a known false positive.
import { execFileSync } from 'node:child_process';

const git = (...args) => execFileSync('git', args, { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
const rangeIdx = process.argv.indexOf('--range');
const target = rangeIdx > -1 ? [process.argv[rangeIdx + 1]] : ['--cached'];

const BLOCKED_PATHS = [
  [/^Private\//, 'Private/ folder (interview material, never public)'],
  [/(^|\/)\.env(\.(?!example$)[^/]+)?$/, '.env file'],
  [/\.(pem|pfx|p12|key|keystore|jks)$/i, 'key or certificate file'],
  [/(^|\/)id_(rsa|dsa|ecdsa|ed25519)(\.pub)?$/, 'SSH key'],
  [/(^|\/)appsettings\.(Development|Local)\.json$/i, 'local appsettings (use user-secrets)'],
  [/(^|\/)(secrets?|[^/]+\.secrets?)\.ya?ml$/i, 'Kubernetes Secret manifest (create it with kubectl instead)'],
];

const RULES = [
  ['Anthropic API key', /sk-ant-[A-Za-z0-9_-]{20,}/],
  // Voyage AI doesn't publish its key format; keys seen in the wild start pa-. Mixed case is required because URL slugs
  // (/docs/pa-getting-started-v3) are lower case. The setting-name rule below is the backstop.
  ['Voyage AI API key', /\bpa-(?=[A-Za-z0-9_-]*[A-Z])(?=[A-Za-z0-9_-]*[a-z])[A-Za-z0-9_-]{30,}/],
  // A value, not code: 20+ characters with a digit, stopping at . [ ( ) ; so config lookups and member access pass.
  ['Voyage AI key setting', /voyage[A-Za-z0-9_]*?(api[_-]?)?key["']?\s*[:=]\s*["']?(?![$<{]|your|changeme|example|placeholder)(?=[^\s"',;#.[()]*\d)[^\s"',;#.[()]{20,}/i],
  ['Hugging Face token', /\bhf_[A-Za-z0-9]{30,}/],
  ['GitLab token', /\bglpat-[A-Za-z0-9_-]{20,}/],
  ['npm token', /\bnpm_[A-Za-z0-9]{36}\b/],
  ['SendGrid API key', /\bSG\.[A-Za-z0-9_-]{16,}\.[A-Za-z0-9_-]{16,}/],
  ['Azure shared access key', /SharedAccessKey=[A-Za-z0-9+/=]{30,}/],
  // The auth scheme is case-insensitive. Lower-case "bearer" is also an ordinary word, so there the token must contain a digit.
  ['Bearer token', /\b(?:Bearer|BEARER|bearer(?=\s+\S*\d))\s+(?![$<{]|[Yy][Oo][Uu][Rr]|[Ee][Xx][Aa][Mm][Pp][Ll][Ee]|[Tt][Oo][Kk][Ee][Nn]\b)[A-Za-z0-9._~+/-]{20,}/],
  ['OpenAI-style API key', /\bsk-(?!ant-)(proj-)?[A-Za-z0-9_-]{20,}/],
  ['GitHub token', /\b(gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,})/],
  ['AWS access key', /\b(AKIA|ASIA)[A-Z0-9]{16}\b/],
  ['Google API key', /\bAIza[0-9A-Za-z_-]{35}\b/],
  ['Slack token', /\bxox[abprs]-[A-Za-z0-9-]{10,}/],
  ['Stripe live key', /\b[sr]k_live_[A-Za-z0-9]{20,}/],
  ['Private key block', /-----BEGIN [A-Z ]*PRIVATE KEY-----/],
  ['JWT', /\beyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}/],
  ['Azure storage key', /AccountKey=[A-Za-z0-9+/=]{40,}/],
  // Connection strings: Password=value followed by ; or a quote or end of line (no spaces, so C# `x.Password = y` is ignored).
  ['Connection string password', /(?<![A-Za-z0-9])(Password|Pwd)=(?![{$<])[^;"'\s]{4,}(;|["']|$)/i],
  // Quoted values for credential-named keys, including prefixed names like DB_PASSWORD or "ApiKey".
  ['Hard-coded credential', /(?<![A-Za-z0-9])(api[_-]?key|secret|client[_-]?secret|passw(or)?d|access[_-]?token|auth[_-]?token)["']?\s*[:=]\s*["'](?!\$|<|your|changeme|example|xxx|placeholder)[^"'\s]{8,}["']/i],
  // Env, YAML and compose style: UPPER_SNAKE credential keys with unquoted values (POSTGRES_PASSWORD=..., API_TOKEN: ...).
  // Names ending _NAME/_ENDPOINT/... (SECRET_NAME, TOKEN_ENDPOINT) and plain URL values are references, not secrets.
  // URLs carrying credentials are caught by the two URL rules below instead.
  ['Credential variable', /^\s*-?\s*[A-Z0-9_]*(PASSWORD|PASSWD|SECRET|API_KEY|APIKEY|TOKEN)(?![A-Z0-9_]*_(NAME|URL|URI|ENDPOINT|FILE|PATH|REF|ID|HEADER)\b)[A-Z0-9_]*\s*[:=]\s*["']?(?![$<{]|your|changeme|example|placeholder|https?:\/\/)[^\s"'#]{6,}/],
  ['Password in URL', /\b[a-z][a-z0-9+.-]*:\/\/[^\s\/:@"']+:(?![$<{*])[^\s@\/"']{3,}@/i],
  ['Webhook URL', /https:\/\/(hooks\.slack\.com\/services\/|(discord|discordapp)\.com\/api\/webhooks\/|[\w-]+\.webhook\.office\.com\/)[^\s"']{10,}/i],
  ['UK mobile number', /(?<!\d)(\+44\s?7\d{3}|07\d{3})\s?\d{3}\s?\d{3}(?!\d)/],
];

// Generic catch-all for unknown key formats: a long, random-looking value (mixed case and digits, high entropy).
// Hex strings (hashes, GUIDs), package integrity hashes, data URIs and lock files are skipped as known noise.
const GENERIC_SKIP_FILES = /(^|\/)(package-lock\.json|yarn\.lock|pnpm-lock\.yaml|packages\.lock\.json)$|\.(svg|map|min\.js|min\.css)$/i;
// Only the hash or data itself is removed before tokenising, so a secret elsewhere on the same line is still checked.
// Limited to the base64 alphabet: minified JSON or HTML has no spaces, so \S+ would also strip a secret that follows.
const GENERIC_STRIP = /\bsha(1|256|384|512)-[A-Za-z0-9+/=]+|base64,[A-Za-z0-9+/=]+/gi;
const entropy = (s) => {
  const counts = {};
  for (const c of s) counts[c] = (counts[c] || 0) + 1;
  return Object.values(counts).reduce((h, n) => h - (n / s.length) * Math.log2(n / s.length), 0);
};
const highEntropy = (text) => {
  for (const [tok] of text.replace(GENERIC_STRIP, ' ').matchAll(/[A-Za-z0-9+/_=-]{32,256}/g)) {
    if (/^[0-9a-f-]+$/i.test(tok)) continue;
    if (!/[a-z]/.test(tok) || !/[A-Z]/.test(tok) || !/\d/.test(tok)) continue;
    // CamelCase identifiers and migration names: skip only when words make up at least half the value,
    // because random keys contain short word-like runs by chance.
    if ((tok.match(/[A-Z][a-z]{3,}/g) || []).join('').length >= tok.length * 0.5) continue;
    if (tok.includes('/') && /\/[A-Za-z][a-z]+\//.test(tok)) continue; // file paths and URL paths
    if (entropy(tok) >= 4.3) return tok;
  }
  return null;
};

const mask = (s) => (s.length <= 8 ? '****' : `${s.slice(0, 4)}…${s.slice(-2)}`);
const hits = [];

let files = [];
try {
  files = git('diff', ...target, '--name-only', '--diff-filter=ACMR', '-z').split('\0').filter(Boolean);
} catch (e) {
  console.error(`secret-scan: could not read changed files: ${e.message}`);
  process.exit(1);
}

for (const f of files) {
  for (const [re, why] of BLOCKED_PATHS) if (re.test(f)) hits.push(`${f}: blocked path (${why})`);
}

const diff = git('diff', ...target, '-U0', '--no-color', '--no-ext-diff', '--diff-filter=ACMR');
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
    const generic = GENERIC_SKIP_FILES.test(file) ? null : highEntropy(text);
    if (generic && !hits.some((h) => h.startsWith(`${file}:${line}:`))) {
      hits.push(`${file}:${line}: High-entropy string, possibly a key (${mask(generic)})`);
    }
  }
  line++;
}

if (hits.length) {
  console.error(`secret-scan: ${rangeIdx > -1 ? 'check failed' : 'commit blocked'}. Possible secrets or private files in the change:`);
  for (const h of hits) console.error(`  - ${h}`);
  console.error('Unstage them, move secrets to user-secrets or env vars, or add `secret-scan:allow` to a line that is a confirmed false positive.');
  process.exit(1);
}
process.exit(0);
