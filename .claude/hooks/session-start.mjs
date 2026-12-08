#!/usr/bin/env node
// SessionStart: enable the git secret check, and reload the last progress backup (if work is pending)
// so a session started after /clear, compaction or a restart picks up where the last one stopped.
import { existsSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { readInput, ensureGitHooks, projectDir } from './lib.mjs';

const input = readInput();
const out = [];

if (ensureGitHooks()) out.push('Enabled the pre-commit secret check (git core.hooksPath = .githooks).');

const latest = join(projectDir, '.claude', 'progress', 'latest.md');
if (existsSync(latest)) {
  out.push(
    `Pending work was backed up before this session started (source: ${input.source || 'unknown'}). ` +
      'Review it, confirm with the user what to continue, and do not redo finished steps:\n\n' +
      readFileSync(latest, 'utf8'),
  );
}

if (out.length) process.stdout.write(out.join('\n\n'));
process.exit(0);
