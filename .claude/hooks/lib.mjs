// Shared helpers for the project's Claude Code hooks.
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';

export const projectDir = process.env.CLAUDE_PROJECT_DIR || process.cwd();

export function readInput() {
  try {
    const raw = readFileSync(0, 'utf8');
    return raw.trim() ? JSON.parse(raw) : {};
  } catch {
    return {};
  }
}

export function git(...args) {
  try {
    return execFileSync('git', args, { cwd: projectDir, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }).trim();
  } catch {
    return '';
  }
}

// Make sure the repo's pre-commit secret check is active (core.hooksPath is local config, not cloned).
export function ensureGitHooks() {
  if (!git('rev-parse', '--git-dir')) return false;
  if (git('config', '--get', 'core.hooksPath') === '.githooks') return false;
  git('config', 'core.hooksPath', '.githooks');
  return true;
}
