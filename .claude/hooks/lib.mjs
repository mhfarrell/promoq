// Shared helpers for the project's Claude Code hooks.
import { execFileSync } from 'node:child_process';
import { readFileSync, realpathSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

// True when the module is the script node was started with (not imported by a test).
// Compared via realpath and case-insensitively, so drive-letter case or slash style can't make a
// guard silently skip its checks.
export function isMain(moduleUrl) {
  if (!process.argv[1]) return false;
  const norm = (p) => {
    try { p = realpathSync(p); } catch { /* keep as given */ }
    return p.replace(/\\/g, '/').toLowerCase();
  };
  return norm(process.argv[1]) === norm(fileURLToPath(moduleUrl));
}

export const projectDir = process.env.CLAUDE_PROJECT_DIR || process.cwd();

// Heredoc bodies (cat > f <<'EOF' ... EOF, git commit -F - <<EOF ...) are data, not commands, so the guards
// drop them before splitting a command into segments. A body fed straight to a shell (bash <<EOF) is
// returned separately so the guards can check it as commands.
const HEREDOC = /([^\n]*?)<<-?[ \t]*(['"]?)(\w+)\2([^\n]*)\n([\s\S]*?)\n[ \t]*\3[ \t]*(?=\n|$)/g;
const FEEDS_SHELL = /\b(bash|sh|zsh|dash|ksh|pwsh|powershell)(\.exe)?(\s+-\w+)*\s*$/i;
export function splitHeredocs(text) {
  const shellBodies = [];
  const stripped = text.replace(HEREDOC, (_, before, _q, _tag, after, body) => {
    if (FEEDS_SHELL.test(before)) shellBodies.push(body);
    return `${before}<<HEREDOC${after}`;
  });
  return { text: stripped, shellBodies };
}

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
