#!/usr/bin/env node
// PreToolUse (Bash|PowerShell): Claude Code may not merge pull requests into main.
// Commits and pushes to main are blocked at the git level (.githooks/pre-commit and pre-push), and
// GitHub branch protection on main/dev blocks direct and force pushes. This hook covers `gh`:
// - `gh pr merge` unless the PR's base is dev (fails closed if the base can't be confirmed)
// - `gh pr merge --auto` (a later re-target would merge into main with no further tool call)
// - re-targeting a PR anywhere but dev (`gh pr edit --base`, REST `base=`, GraphQL `updatePullRequest`)
// - merges through the REST or GraphQL API, and a merge in the same command as any PR edit or API call
// Only real gh invocations are checked (quoted text only when handed to a shell), so commit messages
// and docs that mention these commands are fine.
//
// SOFT GATE: this matches command text and can't be complete. Claude Code uses Matt's GitHub login, so
// GitHub can't tell the two apart, and branch protection (0 approvals) doesn't stop a merge into main.
// See "Guards are a soft gate, not a hard one" in CLAUDE.md. Tests: .claude/hooks/tests/
import { execFileSync } from 'node:child_process';
import { readInput, projectDir, isMain, splitHeredocs } from './lib.mjs';

const QUOTED = /"((?:[^"\\]|\\.)*)"|'([^']*)'|@'([\s\S]*?)'@/g;
const SHELL_ARG = /(?:\b(?:bash|sh|zsh|dash|pwsh|powershell|cmd)(?:\.exe)?\s+(?:-\w+\s+)*(?:-[a-zA-Z]*c[a-zA-Z]*|-Command|\/c)|\beval)\s+\u0000(\d+)\u0000/gi;
const GH = /^\s*(?:\w+=\S*\s+)*gh\s+(\S+)(.*)$/;
const VALUE_FLAGS = new Set(['-t', '--subject', '-b', '--body', '-F', '--body-file', '-A', '--author-email', '--match-head-commit', '-R', '--repo']);

class Blocked extends Error {}
const block = (why) => {
  throw new Blocked(why);
};

/** Real lookup of a PR's base branch; null if it can't be determined. */
export function ghBaseOf(target) {
  try {
    return execFileSync('gh', ['pr', 'view', ...(target ? [target] : []), '--json', 'baseRefName', '-q', '.baseRefName'], {
      cwd: projectDir,
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'ignore'],
      // Well inside Claude Code's hook timeout: a hung lookup must block the merge, not time the hook out.
      timeout: 20000,
    }).trim();
  } catch {
    return null;
  }
}

/** Returns the reason a command is blocked, or null. `baseOf(target)` returns a PR's base branch or null. */
export function checkCommand(cmd, baseOf = ghBaseOf) {
  if (!/\bgh\b/.test(cmd)) return null;
  try {
    analyse(cmd, 0, baseOf);
    return null;
  } catch (e) {
    if (e instanceof Blocked) return e.message;
    throw e;
  }
}

function analyse(input, depth, baseOf) {
  const { text, shellBodies } = splitHeredocs(input);
  if (depth < 2) for (const body of shellBodies) analyse(body, depth + 1, baseOf);
  const quoted = [];
  const flat = text.replace(QUOTED, (_, a, b, c) => `\u0000${quoted.push(a ?? b ?? c ?? '') - 1}\u0000`);
  const resolve = (tok) => (tok ?? '').replace(/\u0000(\d+)\u0000/g, (_, i) => quoted[Number(i)]);

  const segments = flat.split(/&&|\|\||;|\||\n/).map((s) => s.match(GH)).filter(Boolean);
  const isPr = (m, action) => m[1] === 'pr' && new RegExp(`^\\s*${action}\\b`).test(m[2]);
  const merges = segments.filter((m) => isPr(m, 'merge'));
  if (merges.length && segments.some((m) => m[1] === 'api' || isPr(m, 'edit'))) {
    block('merge in a separate command from any PR edit or API call (the base is checked before the command runs).');
  }

  for (const m of segments) {
    const [, group, rest] = m;
    const toks = rest.trim().split(/\s+/).filter(Boolean).map(resolve);

    if (group === 'api') {
      const call = toks.join(' ');
      // GET .../merge only checks whether a PR is merged; PUT/POST (or any field, which makes gh POST) merges.
      const method = (call.match(/(?:^|\s)(?:-X|--method)(?:\s+|=)(\w+)/) ?? [])[1]?.toUpperCase();
      const hasFields = /(?:^|\s)(?:-f|-F|--field|--raw-field|--input)(?:\s|=)/.test(call);
      if (/\/pulls\/[^/\s]+\/merge\b/.test(call) && (method ? method !== 'GET' : hasFields)) {
        block('merging through the REST API is not allowed.');
      }
      const baseField = call.match(/(?:^|\s)(?:-f|-F|--field|--raw-field)(?:\s+|=)base=(\S*)/);
      if (/\/pulls\/[^/\s]+(?:\s|$)/.test(call) && baseField && baseField[1] !== 'dev') {
        block(`re-targeting a PR at ${baseField[1] || '(empty)'} through the REST API is not allowed; PRs from Claude Code target dev.`);
      }
      if (toks[0] === 'graphql' && /\b(mergePullRequest|enablePullRequestAutoMerge|mergeBranch|updatePullRequest)\b/.test(call)) {
        block('merging or re-targeting through the GraphQL API is not allowed.');
      }
      continue;
    }
    if (group !== 'pr') continue;
    const action = toks.shift();

    if (action === 'edit') {
      const i = toks.findIndex((t) => t === '--base' || t === '-B' || t.startsWith('--base='));
      if (i > -1) {
        const value = toks[i].startsWith('--base=') ? toks[i].slice(7) : toks[i + 1];
        if (value !== 'dev') block(`re-targeting a PR at ${value ?? '(missing)'} is not allowed; PRs from Claude Code target dev.`);
      }
      continue;
    }
    if (action !== 'merge') continue;

    if (toks.includes('--auto')) block('auto-merge is not allowed; merge explicitly after review.');
    let target;
    for (let i = 0; i < toks.length; i++) {
      if (VALUE_FLAGS.has(toks[i])) { i++; continue; }
      if (!toks[i].startsWith('-')) { target = toks[i]; break; }
    }
    const base = baseOf(target);
    if (base === null) block(`couldn't confirm the base branch of PR ${target ?? '(current branch)'}, so the merge is blocked.`);
    if (base !== 'dev') block(`PR ${target ?? '(current branch)'} targets ${base}, not dev.`);
  }

  if (depth < 2) {
    for (const s of flat.matchAll(SHELL_ARG)) analyse(quoted[Number(s[1])].replace(/\\"/g, '"'), depth + 1, baseOf);
  }
}

if (isMain(import.meta.url)) {
  // Fail closed: an unexpected error blocks the command rather than letting it through.
  process.on('uncaughtException', (e) => {
    console.error(`branch-guard: internal error (${e.message}); blocking to be safe. Tell Matt if this persists.`);
    process.exit(2);
  });
  const blocked = checkCommand(String(readInput()?.tool_input?.command ?? ''));
  if (blocked) {
    console.error(`branch-guard: ${blocked} Only Matt merges into main. Merge into dev, or ask Matt to merge the dev -> main PR.`);
    process.exit(2);
  }
  process.exit(0);
}
