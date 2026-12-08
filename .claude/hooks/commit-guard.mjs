#!/usr/bin/env node
// PreToolUse (Bash|PowerShell): keep the git hooks (secret scan, branch protection) in force.
// - on `git commit` / `git push`, make sure core.hooksPath points at .githooks
// - block `git commit --no-verify` / `-n` and `git push --no-verify`, including inside quoted sub-shells
// - block overriding or unsetting core.hooksPath (`-c core.hooksPath=`, `git config [--unset|unset] core.hooksPath`)
// - block clearing the CLAUDECODE marker the git hooks use to recognise Claude Code
// Only real git invocations are checked, so commit messages that mention these flags are fine.
// Server-side branch protection and the CI secret scan are the backstops.
import { readInput, ensureGitHooks } from './lib.mjs';

const input = readInput();
const cmd = String(input?.tool_input?.command ?? '');

const block = (why) => {
  console.error(`commit-guard: ${why} The repo's git hooks must run; fix what they report instead.`);
  process.exit(2);
};

// Clearing or overriding CLAUDECODE would make the git hooks treat Claude Code as a person.
const TAMPER = [
  /(^|[\s;&|(])CLAUDECODE=/, // env prefix or export (CLAUDECODE= git push ..., export CLAUDECODE=)
  /\benv\b[^\n;&|]*\s-u\s*CLAUDECODE\b/, // env -u CLAUDECODE
  /\b(unset|Remove-Variable)\s+(-\w+\s+)*CLAUDECODE\b/i, // unset CLAUDECODE
  /\$env:CLAUDECODE\s*=/i, // PowerShell
  /Remove-Item\s+(-\w+\s+)*env:\\?CLAUDECODE\b/i,
  /SetEnvironmentVariable\(\s*["']CLAUDECODE["']/i,
  /\benv\s+-i\b/, // env -i drops the whole environment
];
if (TAMPER.some((re) => re.test(cmd))) block('changing the CLAUDECODE variable is not allowed in this repo.');

if (!/\bgit\b/.test(cmd)) process.exit(0);

const QUOTED = /"((?:[^"\\]|\\.)*)"|'([^']*)'|@'([\s\S]*?)'@/g;
const SHELL_ARG = /(?:\b(?:bash|sh|zsh|dash|pwsh|powershell|cmd)(?:\.exe)?\s+(?:-\w+\s+)*(?:-c|-Command|\/c)|\beval)\s+\u0000(\d+)\u0000/gi;
// git [global options] <subcommand> <args>
const GIT = /^\s*(?:\w+=\S*\s+)*git((?:\s+(?:-c|-C|--git-dir|--work-tree)\s+\S+|\s+--?[\w-]+(?:=\S+)?)*)\s+([\w-]+)(.*)$/;
let needsHooks = false;

function analyse(text, depth) {
  // Replace quoted strings with placeholders so separators and flags inside them are ignored,
  // but keep their contents to resolve quoted values and to look into sub-shell commands.
  const quoted = [];
  const flat = text.replace(QUOTED, (_, a, b, c) => `\u0000${quoted.push(a ?? b ?? c ?? '') - 1}\u0000`);
  const resolve = (tok) => (tok ?? '').replace(/\u0000(\d+)\u0000/g, (_, i) => quoted[Number(i)]);

  for (const segment of flat.split(/&&|\|\||;|\||\n/)) {
    const m = segment.match(GIT);
    if (!m) continue;
    const [, globals, sub, args] = m;
    for (const c of globals.matchAll(/-c\s+(\S+)/g)) {
      if (/^core\.hooksPath=/i.test(resolve(c[1]))) block('overriding core.hooksPath is not allowed in this repo.');
    }
    if (sub === 'config') {
      const toks = args.trim().split(/\s+/).map(resolve);
      const i = toks.findIndex((t) => /^core\.hooksPath$/i.test(t));
      if (i > -1) {
        if (toks.some((t) => /^(--unset(-all)?|unset)$/.test(t))) block('unsetting core.hooksPath is not allowed in this repo.');
        const value = toks[i + 1];
        if (value !== undefined && value !== '.githooks') block('pointing core.hooksPath anywhere but .githooks is not allowed in this repo.');
      }
    }
    if (sub === 'commit') {
      needsHooks = true;
      if (/(^|\s)(--no-verify|-[a-zA-Z]*n[a-zA-Z]*)(?=\s|$)/.test(args)) block('--no-verify / -n is not allowed in this repo.');
    }
    if (sub === 'push') {
      needsHooks = true;
      // For push, -n means --dry-run, so only the long flag skips the pre-push hook.
      if (/(^|\s)--no-verify(?=\s|$)/.test(args)) block('git push --no-verify is not allowed in this repo.');
    }
  }

  // Look inside quoted strings only when they're handed to a shell (bash -c "...", pwsh -Command '...', eval "...").
  if (depth < 2) {
    for (const s of flat.matchAll(SHELL_ARG)) analyse(quoted[Number(s[1])].replace(/\\"/g, '"'), depth + 1);
  }
}
analyse(cmd, 0);

if (needsHooks) ensureGitHooks();
process.exit(0);
