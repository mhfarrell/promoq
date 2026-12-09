// Tests for .githooks/pre-commit, .githooks/pre-push and secret-scan.mjs, in throwaway git repos.
// Run: node --test .claude/hooks/tests/guards.test.mjs .claude/hooks/tests/git-hooks.test.mjs
import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, cpSync, writeFileSync, rmSync, appendFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
let dir;
let repo;
let remote;

const baseEnv = { ...process.env };
delete baseEnv.CLAUDECODE;
const human = baseEnv;
const ai = { ...baseEnv, CLAUDECODE: '1' };
const run = (env, ...args) => spawnSync('git', args, { cwd: repo, env, encoding: 'utf8' }).status === 0;
const scan = (...extra) => spawnSync('node', [join(repo, '.claude/hooks/secret-scan.mjs'), ...extra], { cwd: repo, encoding: 'utf8' });

before(() => {
  dir = mkdtempSync(join(tmpdir(), 'promoq-hooks-'));
  repo = join(dir, 'repo');
  remote = join(dir, 'remote.git');
  execFileSync('git', ['init', '-q', '--bare', '-b', 'main', remote]);
  execFileSync('git', ['init', '-q', '-b', 'main', repo]);
  mkdirSync(join(repo, '.claude'), { recursive: true });
  cpSync(join(root, '.claude', 'hooks'), join(repo, '.claude', 'hooks'), { recursive: true });
  cpSync(join(root, '.githooks'), join(repo, '.githooks'), { recursive: true });
  for (const [k, v] of [['core.hooksPath', '.githooks'], ['user.email', 't@t'], ['user.name', 't'], ['core.autocrlf', 'false']]) {
    execFileSync('git', ['config', k, v], { cwd: repo });
  }
  execFileSync('git', ['remote', 'add', 'origin', remote], { cwd: repo });
});
after(() => rmSync(dir, { recursive: true, force: true }));

test('branch rules: people may use main; Claude Code works on feature branches only', () => {
  writeFileSync(join(repo, 'a.txt'), 'a\n');
  run(human, 'add', 'a.txt');
  assert.ok(run(human, 'commit', '-qm', 'init'), 'human commit on main');
  assert.ok(run(human, 'push', '-q', 'origin', 'main'), 'human push to main');

  appendFileSync(join(repo, 'a.txt'), 'b\n');
  run(ai, 'add', 'a.txt');
  assert.ok(!run(ai, 'commit', '-qm', 'ai'), 'AI commit on main is blocked');

  run(ai, 'switch', '-q', '-c', 'dev');
  assert.ok(run(ai, 'commit', '-qm', 'ai-dev'), 'AI commit on a local dev branch');
  assert.ok(!run(ai, 'push', '-q', 'origin', 'dev'), 'AI push to dev is blocked');
  assert.ok(!run(ai, 'push', '-q', 'origin', 'dev:main'), 'AI push to main is blocked');

  run(ai, 'switch', '-q', '-c', 'feature/x');
  writeFileSync(join(repo, 'c.txt'), 'c\n');
  run(ai, 'add', 'c.txt');
  assert.ok(run(ai, 'commit', '-qm', 'feat'), 'AI commit on a feature branch');
  assert.ok(run(ai, 'push', '-q', 'origin', 'feature/x'), 'AI push of a feature branch');
  assert.ok(!run(ai, 'push', '-q', 'origin', 'HEAD:main'), 'AI push HEAD:main is blocked');
});

// Secrets are assembled at runtime so this file never contains one.
const fake = {
  anthropic: 'sk-ant-api03-' + 'A'.repeat(30),
  github: 'ghp' + '_' + 'b'.repeat(36),
  pw: 'Super' + 'SecretPassw0rd',
  voyage: 'pa' + '-' + 'Zq8' + 'r2LmX5vT9wK3nB7cY1pD4fH6jG0sAeQ',
  random: 'q8Zr2LmX5vT9' + 'wK3nB7cY1pD4fH6jG0sA',
  // 64 characters with word-like runs (Vbnm, Hdsc, Yjeu), as random keys often have.
  long: 'Q7rTzkp2Vbnm9XwLqa4' + 'HdscF8gYjeu1MoiNv5K' + 'trZp3BwxlE6cUhaq0Sd' + 'fgR2nmT',
};

test('secret scan: catches real-looking secrets in the formats this repo uses', () => {
  const lines = [
    `const key = "${fake.anthropic}";`,
    `token: ${fake.github}`,
    'POSTGRES' + `_PASSWORD=${fake.pw}`,
    '  POSTGRES' + `_PASSWORD: "${fake.pw}"`,
    'DB' + `_PASSWORD="${fake.pw}"`,
    'value: Host=db;Database=x;Pass' + 'word=hunter2realpw',
    'SECRET' + '_URL=postgres://u:' + 'realpw@db',
    'SLACK' + '_WEBHOOK_SECRET=https://hooks.slack.com/services/' + 'T000/B000/abcdefghijkl',
    'call 07' + '700 900123',
  ];
  writeFileSync(join(repo, 'leak.txt'), lines.join('\n') + '\n');
  execFileSync('git', ['add', 'leak.txt'], { cwd: repo });
  const r = scan();
  execFileSync('git', ['reset', '-q', 'leak.txt'], { cwd: repo });
  assert.equal(r.status, 1);
  for (let n = 1; n <= lines.length; n++) assert.match(r.stderr, new RegExp(`leak\\.txt:${n}:`), `line ${n} should be caught`);
});

test('secret scan: catches more vendor formats, Voyage AI and unknown random keys', () => {
  const lines = [
    `VOYAGE_KEY_VALUE: ${fake.voyage}`,
    '"Voyage' + `ApiKey": "${'plain' + 'value1234567890abc'}"`,
    'voyage' + `_key = ${'plain' + 'value1234567890abc'}`,
    'hf' + '_' + 'a'.repeat(34),
    'glpat' + '-' + 'c'.repeat(20),
    'npm' + '_' + 'd'.repeat(36),
    'SG' + '.' + 'e'.repeat(22) + '.' + 'f'.repeat(43),
    'Authorization: Bear' + 'er abcdefghijklmnopqrstuvwxyz0123456789',
    `const k = "${fake.random}";`,
    'SharedAccess' + 'Key=' + 'k'.repeat(40),
    `const k2 = "${fake.random}"; // integrity check`,
    `const k3 = "${fake.long}";`,
    `{"integrity":"sha512-abc","key":"${fake.random}"}`,
    'authorization: bear' + 'er abcdefghijklmnopqrstuvwxyz0123456789',
    'AUTHORIZATION: BEAR' + 'ER abcdefghijklmnopqrstuvwxyz0123456789',
  ];
  writeFileSync(join(repo, 'leak2.txt'), lines.join('\n') + '\n');
  execFileSync('git', ['add', 'leak2.txt'], { cwd: repo });
  const r = scan();
  execFileSync('git', ['reset', '-q', 'leak2.txt'], { cwd: repo });
  assert.equal(r.status, 1);
  for (let n = 1; n <= lines.length; n++) assert.match(r.stderr, new RegExp(`leak2\\.txt:${n}:`), `line ${n} should be caught`);
});

test('secret scan: generic rules leave hashes, paths and identifiers alone', () => {
  const lines = [
    'VOYAGE' + '_API_KEY=',
    'VOYAGE' + '_MODEL=voyage-4',
    'Voyage' + 'ApiKey = config["Embedding:ApiKey"];',
    'var voyage' + 'ApiKey = configuration["Voyage:ApiKey"];',
    '_voyage' + 'ApiKey = voyageApiKey;',
    'var voyage' + 'Key = options.Value.ApiKey;',
    'string _voyage' + 'Key = settings.VoyageKey;',
    'Authorization: Bear' + 'er YOUR_VOYAGE_API_KEY_HERE_PLEASE',
    '<a href="/docs/pa-' + 'getting-started-with-voyage-embeddings">',
    '<a href="/docs/pa-' + 'getting-started-with-voyage-embeddings-v3">',
    'voyage' + 'Key = settings2.Key;',
    'voyage' + 'ApiKey = config2024abc;',
    'Authorization: Bear' + 'er <your-token>',
    'Supports bear' + 'er authentication/authorization in the API',
    'use bear' + 'er authentication-with-refresh-tokens',
    'request.Headers.Add("Authorization", $"Bear' + 'er {apiKey}");',
    'migrationBuilder: 20261209120000_AddPassageEmbeddingsAndQuestionSources2',
    'src/ProMoq.Web/Components/Pages/Library/UploadDocuments2024Dialog.razor.cs',
    'id: 3f2504e0-4f89-11d3-9a0c-0305e82c3301 hash 9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08',
    '<script integrity="sha384-oqVuAfXRKap7fdgcCY5uykM6+R9GqQ8K/uxy9rx7HNQlGYl1kPzQho1wx4JwY8wC"></script>',
    'img { background: url(data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk) }',
  ];
  writeFileSync(join(repo, 'ok2.cs'), lines.join('\n') + '\n');
  execFileSync('git', ['add', 'ok2.cs'], { cwd: repo });
  const r = scan();
  execFileSync('git', ['reset', '-q', 'ok2.cs'], { cwd: repo });
  assert.equal(r.status, 0, r.stderr);
});

test('secret scan: leaves ordinary code and references alone', () => {
  const lines = [
    'user.Password = request.Password;',
    'var pwd = new { Password = hashed };',
    'POSTGRES' + '_PASSWORD: ${POSTGRES_PASSWORD:-promoq-local-only}',
    'LLM' + '_API_KEY=',
    'TOKEN' + '_ENDPOINT=https://login.example/oauth',
    '  SECRET' + '_NAME: promoq-secrets',
    'AUTH' + '_TOKEN_URL=/connect/token',
    'DB' + '_URL=postgres://user:${PW}@db/x',
    `ok = "${fake.anthropic}"; // secret-scan:allow`,
  ];
  writeFileSync(join(repo, 'ok.txt'), lines.join('\n') + '\n');
  execFileSync('git', ['add', 'ok.txt'], { cwd: repo });
  const r = scan();
  execFileSync('git', ['reset', '-q', 'ok.txt'], { cwd: repo });
  assert.equal(r.status, 0, r.stderr);
});

test('secret scan: blocks private and secret files by path', () => {
  for (const f of ['Private/notes.md', '.env', 'deploy/k8s/secret.yaml', 'certs/site.pfx']) {
    mkdirSync(join(repo, dirname(f)), { recursive: true });
    writeFileSync(join(repo, f), 'x\n');
    execFileSync('git', ['add', '-f', f], { cwd: repo });
    const r = scan();
    execFileSync('git', ['reset', '-q', f], { cwd: repo });
    assert.equal(r.status, 1, `${f} should be blocked`);
  }
});

test('secret scan: --range mode checks committed changes (CI)', () => {
  run(human, 'switch', '-q', '-c', 'range-test');
  writeFileSync(join(repo, 'r.txt'), `token: ${fake.github}\n`);
  run(human, 'add', 'r.txt');
  // Commit with the hook path overridden, as a clone without the hook would.
  spawnSync('git', ['-c', 'core.hooksPath=/nonexistent', 'commit', '-qm', 'leak'], { cwd: repo, env: human });
  assert.equal(scan('--range', 'main...HEAD').status, 1);
});
