#!/usr/bin/env node
// PreToolUse (Bash|PowerShell): Claude Code may not merge pull requests into main.
// Commits and pushes to main are blocked at the git level (.githooks/pre-commit and pre-push);
// this covers the GitHub side, where `gh pr merge` would otherwise land changes on main.
// Fails closed: if the PR's base branch can't be determined, the merge is blocked.
import { execFileSync } from 'node:child_process';
import { readInput, projectDir } from './lib.mjs';

const input = readInput();
const cmd = String(input?.tool_input?.command ?? '');
if (!/\bgh\b/.test(cmd) || !/\bmerge\b/.test(cmd)) process.exit(0);

const block = (why) => {
  console.error(`branch-guard: ${why} Only Matt merges into main. Merge into dev, or ask Matt to merge the dev -> main PR.`);
  process.exit(2);
};

// Direct API merges bypass `gh pr merge`; don't allow them at all.
if (/\bgh\s+api\b[^\n]*\/pulls\/\d+\/merge\b/.test(cmd)) block('merging through the API is not allowed.');

const flat = cmd.replace(/"(?:[^"\\]|\\.)*"|'[^']*'/g, '""');
for (const segment of flat.split(/&&|\|\||;|\||\n/)) {
  const m = segment.match(/^\s*gh\s+pr\s+merge\b(.*)$/);
  if (!m) continue;
  // First positional argument (number, branch or URL); none means the current branch's PR.
  const target = m[1].trim().split(/\s+/).find((t) => t && !t.startsWith('-') && t !== '""');
  let base = '';
  try {
    base = execFileSync('gh', ['pr', 'view', ...(target ? [target] : []), '--json', 'baseRefName', '-q', '.baseRefName'], {
      cwd: projectDir,
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'ignore'],
    }).trim();
  } catch {
    block(`couldn't confirm the base branch of PR ${target ?? '(current branch)'}, so the merge is blocked.`);
  }
  if (base === 'main') block(`PR ${target ?? '(current branch)'} targets main.`);
}
process.exit(0);
