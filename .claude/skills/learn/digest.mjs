#!/usr/bin/env node
// Boils a Claude Code session transcript (JSONL) down to the signals /learn needs: tokens per model and per
// subagent, tool use, errors, hook blocks, repeated commands and reads, oversized outputs, user corrections.
// Reading the digest costs a few thousand tokens; reading the raw transcript would cost millions.
//
// Usage: node digest.mjs [<transcript.jsonl> | --latest | --previous] [--out <file>]
//   --latest    newest transcript for this project; --previous: the one before it (default: --previous,
//               because the newest is usually the session running /learn)
import { readFileSync, readdirSync, statSync, existsSync, writeFileSync, mkdirSync } from 'node:fs';
import { join, basename, dirname } from 'node:path';
import { homedir } from 'node:os';

const CUT = (s, n) => {
  s = String(s ?? '').replace(/\s+/g, ' ').trim();
  return s.length > n ? `${s.slice(0, n)}…` : s;
};

function readJsonl(path) {
  const out = [];
  for (const line of readFileSync(path, 'utf8').split('\n')) {
    if (!line.trim()) continue;
    try { out.push(JSON.parse(line)); } catch { /* partial last line while the session is live */ }
  }
  return out;
}

const textOf = (content) =>
  typeof content === 'string'
    ? content
    : Array.isArray(content)
      ? content.map((b) => (b?.type === 'text' ? b.text : typeof b?.content === 'string' ? b.content : '')).join('\n')
      : '';

// Sum usage once per API message (one message is split over several transcript entries).
function tokenTotals(entries) {
  const seen = new Set();
  const byModel = {};
  for (const e of entries) {
    if (e.type !== 'assistant' || !e.message?.usage) continue;
    const id = e.message.id || e.uuid;
    if (seen.has(id)) continue;
    seen.add(id);
    const u = e.message.usage;
    const m = (byModel[e.message.model || 'unknown'] ??= { calls: 0, input: 0, cacheWrite: 0, cacheRead: 0, output: 0 });
    m.calls++;
    m.input += u.input_tokens || 0;
    m.cacheWrite += u.cache_creation_input_tokens || 0;
    m.cacheRead += u.cache_read_input_tokens || 0;
    m.output += u.output_tokens || 0;
  }
  return byModel;
}

function analyse(entries) {
  const toolUses = new Map(); // id -> { name, input }
  const toolCount = {};
  const commands = {};
  const reads = {};
  const errors = [];
  const bigOutputs = [];
  const prompts = [];
  const interrupts = [];
  const longTurns = [];
  let first;
  let last;

  for (const e of entries) {
    if (e.timestamp) { first ??= e.timestamp; last = e.timestamp; }
    if (e.type === 'system' && e.subtype === 'turn_duration' && e.durationMs > 5 * 60_000) {
      longTurns.push(`${Math.round(e.durationMs / 60_000)} min (${e.messageCount ?? '?'} messages)`);
    }
    const content = e.message?.content;
    if (e.type === 'assistant' && Array.isArray(content)) {
      for (const b of content) {
        if (b?.type !== 'tool_use') continue;
        toolUses.set(b.id, { name: b.name, input: b.input || {} });
        toolCount[b.name] = (toolCount[b.name] || 0) + 1;
        const cmd = b.input?.command;
        if (cmd && /^(Bash|PowerShell)$/.test(b.name)) {
          const key = CUT(cmd, 120);
          commands[key] = (commands[key] || 0) + 1;
        }
        const file = b.input?.file_path;
        if (file && b.name === 'Read') reads[file] = (reads[file] || 0) + 1;
      }
    }
    if (e.type !== 'user') continue;
    if (typeof content === 'string' || (Array.isArray(content) && !content.some((b) => b?.type === 'tool_result'))) {
      const t = textOf(content).trim();
      if (t.startsWith('[Request interrupted')) interrupts.push(t);
      else if (t && !e.isMeta && !t.startsWith('<') && !e.isSidechain) prompts.push(t);
      continue;
    }
    for (const b of content) {
      if (b?.type !== 'tool_result') continue;
      const use = toolUses.get(b.tool_use_id) || { name: '?', input: {} };
      const out = textOf(b.content);
      const what = CUT(use.input.command || use.input.file_path || use.input.pattern || use.input.description || '', 140);
      if (b.is_error || /hook .*(blocked|denied)|PreToolUse.*(block|deny)|doesn't want to proceed|was rejected/i.test(out.slice(0, 600))) {
        errors.push(`${use.name}: \`${what}\` → ${CUT(out, 300)}`);
      }
      if (out.length > 20_000) bigOutputs.push(`${use.name}: \`${what}\` → ${Math.round(out.length / 1000)}k chars`);
    }
  }
  return { toolCount, commands, reads, errors, bigOutputs, prompts, interrupts, longTurns, first, last };
}

const CORRECTION = /\b(no[,.!]|don'?t|stop|wrong|instead|actually|not what|why did|you forgot|again|still)\b/i;

function fmtTokens(byModel) {
  const rows = Object.entries(byModel).map(
    ([m, t]) => `| ${m} | ${t.calls} | ${t.input} | ${t.cacheWrite} | ${t.cacheRead} | ${t.output} |`,
  );
  return ['| Model | API calls | Input | Cache write | Cache read | Output |', '|---|---|---|---|---|---|', ...rows].join('\n');
}

const top = (obj, min, n) =>
  Object.entries(obj).filter(([, c]) => c >= min).sort((a, b) => b[1] - a[1]).slice(0, n);

export function digest(path) {
  const entries = readJsonl(path);
  const a = analyse(entries);
  const sessionId = basename(path, '.jsonl');
  const subDir = join(dirname(path), sessionId, 'subagents');
  const subs = [];
  const subErrors = [];
  if (existsSync(subDir)) {
    for (const f of readdirSync(subDir).filter((x) => x.endsWith('.jsonl'))) {
      let meta = {};
      try { meta = JSON.parse(readFileSync(join(subDir, f.replace(/\.jsonl$/, '.meta.json')), 'utf8')); } catch { /* no meta */ }
      const se = readJsonl(join(subDir, f));
      const sa = analyse(se);
      const tok = tokenTotals(se);
      const sum = Object.values(tok).reduce((s, t) => ({ io: s.io + t.input + t.cacheWrite + t.cacheRead, out: s.out + t.output }), { io: 0, out: 0 });
      const tools = Object.values(sa.toolCount).reduce((s, c) => s + c, 0);
      subs.push(`| ${meta.agentType || '?'} | ${CUT(meta.description || '', 50)} | ${Object.keys(tok).join(', ')} | ${tools} | ${sum.io} | ${sum.out} | ${sa.errors.length} |`);
      for (const err of sa.errors.slice(0, 5)) subErrors.push(`${meta.agentType || '?'} / ${CUT(meta.description || '', 40)}: ${err}`);
    }
  }

  const corrections = a.prompts.filter((p) => CORRECTION.test(p));
  const lines = [
    `# Session digest: ${sessionId}`,
    '',
    `- **Transcript:** \`${path}\``,
    `- **Span:** ${a.first || '?'} → ${a.last || '?'}`,
    `- **User prompts:** ${a.prompts.length}, **interrupts:** ${a.interrupts.length}, **errors/blocks (main):** ${a.errors.length}, **subagents:** ${subs.length}`,
    '',
    '## Tokens, main session',
    fmtTokens(tokenTotals(entries)),
    '',
    '## Subagents',
    subs.length ? ['| Type | Task | Model | Tool calls | Input incl. cache | Output | Errors |', '|---|---|---|---|---|---|---|', ...subs].join('\n') : '(none)',
    '',
    '## User prompts (in order)',
    ...a.prompts.map((p, i) => `${i + 1}. ${CUT(p, 220)}`),
    '',
    '## Likely corrections or repeats from the user',
    ...(corrections.length ? corrections.map((p) => `- ${CUT(p, 220)}`) : ['(none detected)']),
    '',
    '## Tool calls',
    top(a.toolCount, 1, 30).map(([k, c]) => `${k} ${c}`).join(', ') || '(none)',
    '',
    '## Errors, hook blocks and rejections (main, max 40)',
    ...(a.errors.length ? a.errors.slice(0, 40).map((x) => `- ${x}`) : ['(none)']),
    '',
    '## Errors in subagents (max 5 each)',
    ...(subErrors.length ? subErrors.map((x) => `- ${x}`) : ['(none)']),
    '',
    '## Commands run 3+ times',
    ...(top(a.commands, 3, 15).length ? top(a.commands, 3, 15).map(([k, c]) => `- ${c}× \`${k}\``) : ['(none)']),
    '',
    '## Files read 3+ times',
    ...(top(a.reads, 3, 15).length ? top(a.reads, 3, 15).map(([k, c]) => `- ${c}× \`${k}\``) : ['(none)']),
    '',
    '## Tool outputs over 20k chars (token sinks)',
    ...(a.bigOutputs.length ? a.bigOutputs.slice(0, 15).map((x) => `- ${x}`) : ['(none)']),
    '',
    '## Turns over 5 minutes',
    ...(a.longTurns.length ? a.longTurns.map((x) => `- ${x}`) : ['(none)']),
    '',
  ];
  return lines.join('\n');
}

export function projectTranscripts(projectDir = process.cwd()) {
  const slug = projectDir.replace(/[:\\/]/g, '-').replace(/[^A-Za-z0-9-]/g, '-');
  const dir = join(homedir(), '.claude', 'projects', slug);
  if (!existsSync(dir)) return [];
  return readdirSync(dir)
    .filter((f) => f.endsWith('.jsonl'))
    .map((f) => join(dir, f))
    .sort((x, y) => statSync(y).mtimeMs - statSync(x).mtimeMs);
}

// A path is used as given; a bare session id is looked up among the project's transcripts.
export function resolveTranscript(arg, list) {
  if (!arg || existsSync(arg) || /[\\/]/.test(arg)) return arg;
  const id = arg.replace(/\.jsonl$/, '');
  return list.find((p) => basename(p, '.jsonl') === id) || (list[0] ? join(dirname(list[0]), `${id}.jsonl`) : arg);
}

if (process.argv[1] && basename(process.argv[1]) === 'digest.mjs') {
  const args = process.argv.slice(2);
  const outIdx = args.indexOf('--out');
  const out = outIdx >= 0 ? args[outIdx + 1] : null;
  const target = args.find((x, i) => !x.startsWith('--') && (outIdx < 0 || i !== outIdx + 1));
  const list = projectTranscripts(process.env.CLAUDE_PROJECT_DIR || process.cwd());
  const path = resolveTranscript(target, list) || (args.includes('--latest') ? list[0] : list[1]);
  if (!path || !existsSync(path)) {
    console.error('No transcript found. Pass a path to a session .jsonl.');
    process.exit(1);
  }
  const md = digest(path);
  if (out) {
    mkdirSync(dirname(out), { recursive: true });
    writeFileSync(out, md);
    console.log(out);
  } else process.stdout.write(md);
}
