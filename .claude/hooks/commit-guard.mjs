#!/usr/bin/env node
// PreToolUse (Bash|PowerShell): keep the repo's git hooks (secret scan, branch protection) in force.
//
// SOFT GATE. This matches command text, and shell commands can be spelt in endless equivalent ways
// (scripts written to a file, aliases, variables, other tools). It catches mistakes and obvious bypasses,
// not a determined one. See "Guards are a soft gate, not a hard one" in CLAUDE.md.
//
// - on `git commit` / `git push`, make sure core.hooksPath points at .githooks
// - block --no-verify (and its abbreviations) on commit and push, and -n on commit
// - block overriding, unsetting or removing core.hooksPath (-c, GIT_CONFIG_* env, git config ...)
// - block clearing the CLAUDECODE marker the git hooks use to recognise Claude Code
// Quoted text is only analysed when it's handed to a shell (bash -c "...", eval "...") or is an argument
// of the command being checked, so commit messages and search patterns that mention these things are fine.
// Tests: .claude/hooks/tests/
import { readInput, ensureGitHooks, isMain, splitHeredocs } from './lib.mjs';

const QUOTED = /"((?:[^"\\]|\\.)*)"|'([^']*)'|@'([\s\S]*?)'@/g;
const SHELL_ARG = /(?:\b(?:bash|sh|zsh|dash|pwsh|powershell|cmd)(?:\.exe)?\s+(?:-\w+\s+)*(?:-[a-zA-Z]*c[a-zA-Z]*|-Command|\/c)|\beval)\s+\u0000(\d+)\u0000/gi;
const GIT = /^\s*(?:[\w]+=\S*\s+)*git((?:\s+(?:-c|-C|--git-dir|--work-tree)\s+\S+|\s+--?[\w-]+(?:=\S+)?)*)\s+([\w-]+)(.*)$/;
const NO_VERIFY = /(^|\s)--no-veri\w*(?=\s|=|$)/; // git accepts unique abbreviations (--no-veri, --no-verif)
const ENV_PREFIX = String.raw`(^|[\s;&|(]|\$env:)`; // shell prefix/export, or PowerShell $env:

class Blocked extends Error {}
const block = (why) => {
  throw new Blocked(why);
};

/** Returns { blocked: string | null, needsHooks: boolean } for a shell command. */
export function checkCommand(cmd) {
  const state = { needsHooks: false };
  if (!/\bgit\b|CLAUDECODE|GIT_CONFIG/i.test(cmd)) return { blocked: null, needsHooks: false };
  try {
    analyse(cmd, 0, state);
    return { blocked: null, needsHooks: state.needsHooks };
  } catch (e) {
    if (e instanceof Blocked) return { blocked: e.message, needsHooks: false };
    throw e;
  }
}

function analyse(input, depth, state) {
  const { text, shellBodies } = splitHeredocs(input);
  if (depth < 2) for (const body of shellBodies) analyse(body, depth + 1, state);
  const quoted = [];
  const flat = text.replace(QUOTED, (_, a, b, c) => `\u0000${quoted.push(a ?? b ?? c ?? '') - 1}\u0000`);
  const resolve = (tok) => (tok ?? '').replace(/\u0000(\d+)\u0000/g, (_, i) => quoted[Number(i)]);

  // Clearing CLAUDECODE would make the git hooks treat Claude Code as a person.
  const TAMPER = [
    new RegExp(`${ENV_PREFIX}CLAUDECODE\\s*=`, 'i'), // env prefix, export, PowerShell $env:
    /\benv\s+(-\w*i\w*|--ignore-environment)\b/, // env -i drops the whole environment
    /\b(unset|Remove-Variable)\s+(-\w+\s+)*CLAUDECODE\b/i,
    /\b(Remove-Item|Set-Item|Clear-Item)\s+(-\w+\s+)*env:\\?CLAUDECODE\b/i,
  ];
  if (TAMPER.some((re) => re.test(flat))) block('changing the CLAUDECODE variable is not allowed in this repo.');
  // Config injected through the environment overrides the repo's core.hooksPath.
  if (new RegExp(`${ENV_PREFIX}(export\\s+)?GIT_CONFIG_(COUNT|KEY_\\d+|VALUE_\\d+|PARAMETERS)\\b`, 'i').test(flat) ||
      /\b(Set-Item|New-Item)\s+(-\w+\s+)*env:\\?GIT_CONFIG_/i.test(flat)) {
    block('injecting git config through GIT_CONFIG_* variables is not allowed in this repo.');
  }
  for (const m of flat.matchAll(/SetEnvironmentVariable\(\s*(\u0000\d+\u0000)/gi)) {
    const name = resolve(m[1]);
    if (name === 'CLAUDECODE') block('changing the CLAUDECODE variable is not allowed in this repo.');
    if (/^GIT_CONFIG_/i.test(name)) block('injecting git config through GIT_CONFIG_* variables is not allowed in this repo.');
  }

  for (const segment of flat.split(/&&|\|\||;|\||\n/)) {
    // env with quoted arguments: env 'CLAUDECODE=' git ..., env -u "CLAUDECODE" git ...
    const envCmd = segment.match(/^\s*env\b(.*)$/);
    if (envCmd) {
      const toks = envCmd[1].trim().split(/\s+/).map(resolve);
      if (toks.some((t, i) => /^CLAUDECODE=/.test(t) || (/^(-u|--unset)$/.test(t) && toks[i + 1] === 'CLAUDECODE') || t === '--unset=CLAUDECODE' || t === '-uCLAUDECODE')) {
        block('changing the CLAUDECODE variable is not allowed in this repo.');
      }
    }

    const m = segment.match(GIT);
    if (!m) continue;
    const [, globals, sub, args] = m;
    for (const c of globals.matchAll(/-c\s+(\S+)/g)) {
      if (/^core\.hooksPath=/i.test(resolve(c[1]))) block('overriding core.hooksPath is not allowed in this repo.');
    }
    if (sub === 'config') {
      const toks = args.trim().split(/\s+/).map(resolve);
      if (toks.some((t, i) => /^--(remove|rename)-section$/.test(t) && /^core$/i.test(toks[i + 1] ?? ''))) {
        block('removing the [core] config section is not allowed in this repo.');
      }
      const i = toks.findIndex((t) => /^core\.hooksPath$/i.test(t));
      if (i > -1) {
        if (toks.some((t) => /^(--unset(-all)?|unset)$/.test(t))) block('unsetting core.hooksPath is not allowed in this repo.');
        const value = toks[i + 1];
        if (value !== undefined && value !== '.githooks') block('pointing core.hooksPath anywhere but .githooks is not allowed in this repo.');
      }
    }
    if (sub === 'commit') {
      state.needsHooks = true;
      if (NO_VERIFY.test(args) || /(^|\s)-[a-zA-Z]*n[a-zA-Z]*(?=\s|$)/.test(args)) block('--no-verify / -n is not allowed in this repo.');
    }
    if (sub === 'push') {
      state.needsHooks = true;
      // For push, -n means --dry-run, so only --no-verify (or an abbreviation) skips the pre-push hook.
      if (NO_VERIFY.test(args)) block('git push --no-verify is not allowed in this repo.');
    }
  }

  if (depth < 2) {
    for (const s of flat.matchAll(SHELL_ARG)) analyse(quoted[Number(s[1])].replace(/\\"/g, '"'), depth + 1, state);
  }
}

if (isMain(import.meta.url)) {
  // Fail closed: an unexpected error blocks the command rather than letting it through.
  process.on('uncaughtException', (e) => {
    console.error(`commit-guard: internal error (${e.message}); blocking to be safe. Tell Matt if this persists.`);
    process.exit(2);
  });
  const { blocked, needsHooks } = checkCommand(String(readInput()?.tool_input?.command ?? ''));
  if (blocked) {
    console.error(`commit-guard: ${blocked} The repo's git hooks must run; fix what they report instead.`);
    process.exit(2);
  }
  if (needsHooks) ensureGitHooks();
  process.exit(0);
}
