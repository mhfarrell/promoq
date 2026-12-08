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
