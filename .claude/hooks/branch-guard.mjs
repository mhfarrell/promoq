#!/usr/bin/env node
// PreToolUse (Bash|PowerShell): Claude Code may not merge pull requests into main.
// Commits and pushes to main are blocked at the git level (.githooks/pre-commit and pre-push), and
// GitHub branch protection on main/dev is the server-side backstop. This hook covers `gh`:
// - `gh pr merge` when the PR's base is main (fails closed if the base can't be confirmed)
// - `gh pr merge --auto` (a later re-target would merge into main with no further tool call)
// - `gh pr edit --base main` (re-targeting a PR at main)
// - merges through the REST or GraphQL API
// - re-targeting a PR through the REST or GraphQL API, and merging in the same command as any edit
// Quoted sub-shells (bash -lc "...", pwsh -Command '...', eval "...") are checked too.
//
// SOFT GATE: this matches command text and can't be complete. Claude Code uses Matt's GitHub login, so
// GitHub can't tell the two apart, and branch protection (0 approvals) doesn't stop a merge into main.
// See "Branching" in CLAUDE.md for the risks.
import { execFileSync } from 'node:child_process';
import { readInput, projectDir } from './lib.mjs';

const input = readInput();
const cmd = String(input?.tool_input?.command ?? '');
if (!/\bgh\b/.test(cmd)) process.exit(0);

const block = (why) => {
  console.error(`branch-guard: ${why} Only Matt merges into main. Merge into dev, or ask Matt to merge the dev -> main PR.`);
  process.exit(2);
};

// API merges and re-targeting bypass `gh pr merge` / `gh pr edit` entirely.
if (/\bgh\s+api\b[^\n]*\/pulls\/[^/\s"']+\/merge\b/.test(cmd)) block('merging through the REST API is not allowed.');
if (/\bgh\s+api\b[^\n]*\/pulls\/[^/\s"']+(?![/\w])/.test(cmd) && /(^|\s)(-f|-F|--field|--raw-field)\s+["']?base=/.test(cmd)) {
  block('changing a PR base through the REST API is not allowed.');
}
if (/\bgh\s+api\s+graphql\b/.test(cmd) && /\b(mergePullRequest|enablePullRequestAutoMerge|mergeBranch|updatePullRequest|baseRefName)\b/.test(cmd)) {
  block('merging or re-targeting through the GraphQL API is not allowed.');
}
// The base is checked before the command runs, so an edit earlier in the same command could re-target the PR.
if (/\bgh\s+pr\s+merge\b/.test(cmd) && /\bgh\s+(api|pr\s+edit)\b/.test(cmd)) {
  block('merge in a separate command from any PR edit or API call.');
}

const QUOTED = /"((?:[^"\\]|\\.)*)"|'([^']*)'|@'([\s\S]*?)'@/g;
const SHELL_ARG = /(?:\b(?:bash|sh|zsh|dash|pwsh|powershell|cmd)(?:\.exe)?\s+(?:-\w+\s+)*(?:-[a-zA-Z]*c[a-zA-Z]*|-Command|\/c)|\beval)\s+\u0000(\d+)\u0000/gi;

function baseOf(target) {
  try {
    return execFileSync('gh', ['pr', 'view', ...(target ? [target] : []), '--json', 'baseRefName', '-q', '.baseRefName'], {
      cwd: projectDir,
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'ignore'],
    }).trim();
  } catch {
    return null;
  }
}

function analyse(text, depth) {
  const quoted = [];
  const flat = text.replace(QUOTED, (_, a, b, c) => `\u0000${quoted.push(a ?? b ?? c ?? '') - 1}\u0000`);
  const resolve = (tok) => (tok ?? '').replace(/\u0000(\d+)\u0000/g, (_, i) => quoted[Number(i)]);

  for (const segment of flat.split(/&&|\|\||;|\||\n/)) {
    const m = segment.match(/^\s*(?:\w+=\S*\s+)*gh\s+pr\s+(merge|edit)\b(.*)$/);
    if (!m) continue;
    const [, action, rest] = m;
    const toks = rest.trim().split(/\s+/).filter(Boolean).map(resolve);

    if (action === 'edit') {
      const i = toks.findIndex((t) => t === '--base' || t === '-B' || t.startsWith('--base='));
      if (i > -1) {
        const value = toks[i].startsWith('--base=') ? toks[i].slice(7) : toks[i + 1];
        if (value !== 'dev') block(`re-targeting a PR at ${value ?? '(missing)'} is not allowed; PRs from Claude Code target dev.`);
      }
      continue;
    }

    if (toks.includes('--auto')) block('auto-merge is not allowed; merge explicitly after review.');
    // First positional argument (number, branch or URL), skipping the values of flags that take one.
    const VALUE_FLAGS = new Set(['-t', '--subject', '-b', '--body', '-F', '--body-file', '-A', '--author-email', '--match-head-commit', '-R', '--repo']);
    let target;
    for (let i = 0; i < toks.length; i++) {
      if (VALUE_FLAGS.has(toks[i])) { i++; continue; }
      if (!toks[i].startsWith('-')) { target = toks[i]; break; }
    }
    const base = baseOf(target);
    if (base === null) block(`couldn't confirm the base branch of PR ${target ?? '(current branch)'}, so the merge is blocked.`);
    if (base !== 'dev') block(`PR ${target ?? '(current branch)'} targets ${base}, not dev.`);
  }

  // Look inside quoted strings only when they're handed to a shell (bash -c "...", pwsh -Command '...', eval "...").
  if (depth < 2) {
    for (const s of flat.matchAll(SHELL_ARG)) analyse(quoted[Number(s[1])].replace(/\\"/g, '"'), depth + 1);
  }
}
analyse(cmd, 0);
process.exit(0);
