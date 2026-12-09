// Tests for the /learn session digest and its Stop/SessionEnd hook, against a synthetic transcript.
// Run: node --test .claude/hooks/tests/learn.test.mjs
import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, writeFileSync, readFileSync, existsSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { digest, resolveTranscript } from '../../skills/learn/digest.mjs';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
let dir;
let transcript;

const usage = (o) => ({ input_tokens: 10, cache_creation_input_tokens: 100, cache_read_input_tokens: 1000, output_tokens: o });
const assistant = (id, content, out = 5) => ({ type: 'assistant', timestamp: '2026-12-09T10:00:00Z', message: { id, model: 'claude-opus-5-5', usage: usage(out), content } });
const toolUse = (id, name, input) => ({ type: 'tool_use', id, name, input });
const result = (id, content, isError = false) => ({ type: 'user', message: { content: [{ type: 'tool_result', tool_use_id: id, content, is_error: isError }] } });
const prompt = (text) => ({ type: 'user', message: { content: text } });

before(() => {
  dir = mkdtempSync(join(tmpdir(), 'promoq-learn-'));
  transcript = join(dir, 'sess-1.jsonl');
  const lines = [
    prompt('start epic one'),
    // One API message split over two entries: tokens must be counted once.
    assistant('m1', [{ type: 'text', text: 'ok' }]),
    assistant('m1', [toolUse('t1', 'Bash', { command: 'dotnet build' })]),
    result('t1', 'error CS1061', true),
    assistant('m2', [toolUse('t2', 'Bash', { command: 'dotnet build' })]),
    result('t2', 'ok'),
    assistant('m3', [toolUse('t3', 'Bash', { command: 'dotnet build' })]),
    result('t3', 'x'.repeat(25_000)),
    prompt("no, don't merge it yet"),
    { type: 'system', subtype: 'turn_duration', durationMs: 6 * 60_000, messageCount: 9 },
    '{"truncated',
  ];
  writeFileSync(transcript, lines.map((l) => (typeof l === 'string' ? l : JSON.stringify(l))).join('\n'));
  const subs = join(dir, 'sess-1', 'subagents');
  mkdirSync(subs, { recursive: true });
  writeFileSync(join(subs, 'agent-a.jsonl'), [assistant('s1', [toolUse('u1', 'Read', { file_path: 'a.cs' })]), result('u1', 'denied by PreToolUse hook: blocked')].map((l) => JSON.stringify(l)).join('\n'));
  writeFileSync(join(subs, 'agent-a.meta.json'), JSON.stringify({ agentType: 'tester', description: 'review tests' }));
});
after(() => rmSync(dir, { recursive: true, force: true }));

test('digest: counts each API message once and tolerates a partial last line', () => {
  const md = digest(transcript);
  assert.match(md, /\| claude-opus-5-5 \| 3 \| 30 \| 300 \| 3000 \| 15 \|/);
});

test('digest: reports errors, repeats, big outputs, long turns and corrections', () => {
  const md = digest(transcript);
  assert.match(md, /Bash: `dotnet build` → error CS1061/);
  assert.match(md, /3× `dotnet build`/);
  assert.match(md, /25k chars/);
  assert.match(md, /6 min/);
  assert.match(md, /Likely corrections[\s\S]*don't merge it yet/);
  assert.match(md, /1\. start epic one/);
});

test('digest: includes subagents with their type, tokens and hook blocks', () => {
  const md = digest(transcript);
  assert.match(md, /\| tester \| review tests \| claude-opus-5-5 \| 1 \| 1110 \| 5 \| 1 \|/);
  assert.match(md, /tester \/ review tests: Read: `a\.cs` → denied by PreToolUse hook/);
});

test('resolveTranscript: a bare session id finds its transcript; paths pass through', () => {
  const other = join(dir, 'sess-0.jsonl');
  assert.equal(resolveTranscript('sess-1', [other, transcript]), transcript);
  assert.equal(resolveTranscript('sess-1.jsonl', [transcript]), transcript);
  assert.equal(resolveTranscript('sess-9', [other]), join(dir, 'sess-9.jsonl'));
  assert.equal(resolveTranscript(transcript, []), transcript);
  assert.equal(resolveTranscript(undefined, [transcript]), undefined);
});

const runHook = (input, project) =>
  spawnSync('node', [join(root, '.claude', 'hooks', 'learn-digest.mjs')], {
    input: JSON.stringify(input),
    env: { ...process.env, CLAUDE_PROJECT_DIR: project },
    encoding: 'utf8',
  });

test('hook: writes the digest to .claude/learn/pending/<session>.md', () => {
  const project = join(dir, 'proj');
  const r = runHook({ hook_event_name: 'SessionEnd', reason: 'clear', transcript_path: transcript }, project);
  assert.equal(r.status, 0);
  const out = join(project, '.claude', 'learn', 'pending', 'sess-1.md');
  assert.ok(existsSync(out));
  assert.match(readFileSync(out, 'utf8'), /# Session digest: sess-1/);
});

test('hook: missing transcript or empty input exits 0 and writes nothing', () => {
  const project = join(dir, 'proj2');
  assert.equal(runHook({ transcript_path: join(dir, 'nope.jsonl') }, project).status, 0);
  assert.equal(runHook({}, project).status, 0);
  assert.ok(!existsSync(join(project, '.claude', 'learn')));
});

test('session-start: mentions pending digests except the current session', () => {
  const project = join(dir, 'proj3');
  const pending = join(project, '.claude', 'learn', 'pending');
  mkdirSync(pending, { recursive: true });
  const run = (sessionId) =>
    spawnSync('node', [join(root, '.claude', 'hooks', 'session-start.mjs')], {
      input: JSON.stringify({ session_id: sessionId, source: 'startup' }),
      cwd: project,
      env: { ...process.env, CLAUDE_PROJECT_DIR: project },
      encoding: 'utf8',
    }).stdout;
  writeFileSync(join(pending, 'cur.md'), '#');
  assert.doesNotMatch(run('cur'), /session digest/);
  writeFileSync(join(pending, 'old.md'), '#');
  assert.match(run('cur'), /1 session digest\(s\).*\/learn/);
});
