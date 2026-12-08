#!/usr/bin/env node
// PreToolUse (Bash|PowerShell): on `git commit`, make sure the secret-scan pre-commit hook is enabled
// and block attempts to skip it with --no-verify / -n.
import { readInput, ensureGitHooks } from './lib.mjs';

const input = readInput();
const cmd = String(input?.tool_input?.command ?? '');
if (!/\bgit\b[^\n;|&]*\bcommit\b/.test(cmd)) process.exit(0);

ensureGitHooks();

// Look only at flags outside quoted strings so a commit message containing "-n" doesn't trip it.
const unquoted = cmd.replace(/"(?:[^"\\]|\\.)*"|'[^']*'|@'[\s\S]*?'@/g, '""');
// Only the arguments of each `git ... commit` invocation, up to the next command separator.
const commitArgs = [...unquoted.matchAll(/\bgit\b[^\n;|&]*?\bcommit\b([^\n;|&]*)/g)].map((m) => m[1]).join(' ');
if (/(^|\s)(--no-verify|-[a-zA-Z]*n[a-zA-Z]*)(?=\s|$)/.test(commitArgs)) {
  console.error('commit-guard: --no-verify is not allowed in this repo; the pre-commit secret check must run. Fix what it reports instead.');
  process.exit(2);
}
process.exit(0);
