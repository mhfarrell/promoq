#!/usr/bin/env node
// SessionStart: enable the git secret check, and reload the last progress backup (if work is pending)
// so a session started after /clear, compaction or a restart picks up where the last one stopped.
import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { readInput, ensureGitHooks, git, projectDir } from './lib.mjs';

const input = readInput();
const out = [];

if (ensureGitHooks()) out.push('Enabled the pre-commit secret check (git core.hooksPath = .githooks).');

if (git('branch', '--show-current') === 'main') {
  out.push(
    'You are on main. Claude Code may not commit, push or merge to main (git hooks and branch-guard enforce this). ' +
      'Before changing anything: `git switch dev && git pull`, then `git switch -c <feature-branch>`, and open the PR with `--base dev`.',
  );
}

const latest = join(projectDir, '.claude', 'progress', 'latest.md');
if (existsSync(latest)) {
  out.push(
    `Pending work was backed up before this session started (source: ${input.source || 'unknown'}). ` +
      'Review it, confirm with the user what to continue, and do not redo finished steps:\n\n' +
      readFileSync(latest, 'utf8'),
  );
}

const pending = join(projectDir, '.claude', 'learn', 'pending');
const current = input.session_id ? `${input.session_id}.md` : '';
const digests = existsSync(pending) ? readdirSync(pending).filter((f) => f.endsWith('.md') && f !== current) : [];
if (digests.length) {
  out.push(
    `${digests.length} session digest(s) are waiting in .claude/learn/pending/. ` +
      'Mention once, in one line, that the user can run /learn to tune the setup from them; do not run it unasked.',
  );
}

if (out.length) process.stdout.write(out.join('\n\n'));
process.exit(0);
