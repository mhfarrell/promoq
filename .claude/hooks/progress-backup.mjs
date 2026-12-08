#!/usr/bin/env node
// Stop / PreCompact / SessionEnd: if work is pending (uncommitted changes or unpushed commits),
// write a progress backup to .claude/progress/latest.md (gitignored). SessionStart reloads it
// after /clear, compaction or a fresh start. Clean state removes the backup.
import { mkdirSync, writeFileSync, readFileSync, rmSync, existsSync, readdirSync, copyFileSync } from 'node:fs';
import { join } from 'node:path';
import { readInput, git, projectDir } from './lib.mjs';

const input = readInput();
const event = input.hook_event_name || 'unknown';
const dir = join(projectDir, '.claude', 'progress');
const latest = join(dir, 'latest.md');

if (!git('rev-parse', '--git-dir')) process.exit(0);

const branch = git('branch', '--show-current') || '(detached)';
const status = git('status', '--porcelain');
const upstream = git('rev-parse', '--abbrev-ref', '--symbolic-full-name', '@{u}');
const unpushed = upstream ? git('log', '--oneline', `${upstream}..HEAD`) : git('log', '--oneline', '-10', 'HEAD', '--not', '--remotes');

if (!status && !unpushed) {
  if (existsSync(latest)) rmSync(latest);
  process.exit(0);
}

function lastExchange(path) {
  if (!path || !existsSync(path)) return { user: '', assistant: '' };
  const textOf = (content) =>
    typeof content === 'string'
      ? content
      : Array.isArray(content)
        ? content.filter((b) => b?.type === 'text').map((b) => b.text).join('\n')
        : '';
  let user = '';
  let assistant = '';
  try {
    for (const l of readFileSync(path, 'utf8').split('\n')) {
      if (!l.trim()) continue;
      let e;
      try { e = JSON.parse(l); } catch { continue; }
      const t = textOf(e?.message?.content).trim();
      if (!t || e.isMeta) continue;
      if (e.type === 'user' && !t.startsWith('<')) user = t;
      else if (e.type === 'assistant') assistant = t;
    }
  } catch { /* transcript unreadable: skip */ }
  const cut = (s, n) => (s.length > n ? `${s.slice(0, n)}…` : s);
  return { user: cut(user, 1500), assistant: cut(assistant, 2500) };
}

const { user, assistant } = lastExchange(input.transcript_path);
const stamp = new Date().toISOString();
const body = `# Progress backup (auto)

- **Saved:** ${stamp} on \`${event}\`${input.reason ? ` (${input.reason})` : ''}
- **Branch:** \`${branch}\`${upstream ? ` tracking \`${upstream}\`` : ' (no upstream)'}
- **Transcript:** \`${input.transcript_path || 'unknown'}\`

## Uncommitted changes
\`\`\`
${status || '(none)'}
\`\`\`

${status ? `\`\`\`\n${git('diff', 'HEAD', '--stat') || '(untracked files only)'}\n\`\`\`\n` : ''}
## Unpushed commits
\`\`\`
${unpushed || '(none)'}
\`\`\`

## Last request
${user || '(not captured)'}

## Last reply
${assistant || '(not captured)'}
`;

mkdirSync(dir, { recursive: true });
writeFileSync(latest, body);

// Keep a timestamped history for session boundaries, newest 10 only.
if (event !== 'Stop') {
  copyFileSync(latest, join(dir, `${stamp.replace(/[:.]/g, '-')}-${event}.md`));
  const old = readdirSync(dir).filter((f) => f !== 'latest.md').sort().slice(0, -10);
  for (const f of old) rmSync(join(dir, f));
}
process.exit(0);
