#!/usr/bin/env node
// PreToolUse (Bash|PowerShell): keep the pre-commit secret scan in force.
// - on `git commit`, make sure core.hooksPath points at .githooks
// - block `git commit --no-verify` / `-n`, including inside quoted sub-shells (bash -c "...")
// - block overriding or unsetting core.hooksPath (`git -c core.hooksPath=...`, `git config [--unset] core.hooksPath`)
// Only real git invocations are checked, so commit messages that mention these flags are fine.
// The CI secret-scan job is the backstop for anything that still gets past this.
import { readInput, ensureGitHooks } from './lib.mjs';

const input = readInput();
const cmd = String(input?.tool_input?.command ?? '');
if (!/\bgit\b/.test(cmd)) process.exit(0);

const block = (why) => {
  console.error(`commit-guard: ${why} The pre-commit secret check must run; fix what it reports instead.`);
  process.exit(2);
};

const QUOTED = /"((?:[^"\\]|\\.)*)"|'([^']*)'|@'([\s\S]*?)'@/g;
// git [global options] <subcommand> <args>
const GIT = /^\s*(?:\w+=\S*\s+)*git((?:\s+(?:-c|-C|--git-dir|--work-tree)\s+\S+|\s+--?[\w-]+(?:=\S+)?)*)\s+([\w-]+)(.*)$/;
let isCommit = false;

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
        if (toks.some((t) => /^--unset(-all)?$/.test(t))) block('unsetting core.hooksPath is not allowed in this repo.');
        const value = toks[i + 1];
        if (value !== undefined && value !== '.githooks') block('pointing core.hooksPath anywhere but .githooks is not allowed in this repo.');
      }
    }
    if (sub === 'commit') {
      isCommit = true;
      if (/(^|\s)(--no-verify|-[a-zA-Z]*n[a-zA-Z]*)(?=\s|$)/.test(args)) block('--no-verify / -n is not allowed in this repo.');
    }
  }

  // Look inside quoted strings that are themselves git commands (bash -c "git commit ...").
  if (depth < 2) {
    for (const inner of quoted) {
      if (/^\s*(?:\w+=\S*\s+)*git\s/.test(inner)) analyse(inner.replace(/\\"/g, '"'), depth + 1);
    }
  }
}
analyse(cmd, 0);

if (isCommit) ensureGitHooks();
process.exit(0);
