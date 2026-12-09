// Tests for the commit-guard and branch-guard PreToolUse hooks.
// Run: node --test .claude/hooks/tests/guards.test.mjs .claude/hooks/tests/git-hooks.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { dirname, join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { tmpdir } from 'node:os';
import { checkCommand as commitGuard } from '../commit-guard.mjs';
import { checkCommand as branchGuard } from '../branch-guard.mjs';

// Entry point: run each guard as Claude Code does (JSON on stdin, exit 2 = block), so a guard that
// silently allows everything (entry check, input parsing) fails here. Commands chosen to block or
// allow before any network call or `git config` side effect.
const hooksDir = join(dirname(fileURLToPath(import.meta.url)), '..');
const runHook = (guard, command, cwd = process.cwd(), path = join(hooksDir, `${guard}.mjs`)) =>
  spawnSync('node', [path], { cwd, input: JSON.stringify({ tool_input: { command } }), encoding: 'utf8' }).status;

for (const [guard, blocked, allowed] of [
  ['commit-guard', 'git commit --no-verify -m x', 'git status'],
  ['branch-guard', 'gh pr merge 1 --auto', 'gh pr view 1'],
]) {
  test(`${guard} as a hook: blocks with exit 2, allows with exit 0`, () => {
    assert.equal(runHook(guard, blocked), 2);
    assert.equal(runHook(guard, allowed), 0);
  });
  test(`${guard} as a hook: blocks whatever the path spelling`, () => {
    const abs = join(hooksDir, `${guard}.mjs`);
    assert.equal(runHook(guard, blocked, tmpdir(), relative(tmpdir(), abs)), 2, 'relative path');
    if (process.platform === 'win32') {
      assert.equal(runHook(guard, blocked, process.cwd(), abs.toLowerCase()), 2, 'lower-case path');
      assert.equal(runHook(guard, blocked, process.cwd(), abs.replace(/\\/g, '/')), 2, 'forward slashes');
    }
  });
}

const cases = (fn, list) => {
  for (const [expect, command] of list) {
    test(`${expect}: ${command}`, () => {
      const reason = fn(command);
      if (expect === 'block') assert.ok(reason, `expected block: ${command}`);
      else assert.equal(reason, null, `expected allow, got "${reason}": ${command}`);
    });
  }
};

// commit-guard: the hooks must run; the Claude Code marker must not be cleared.
const commit = (command) => commitGuard(command).blocked;

test('commit-guard: commit and push ask for the git hooks to be enabled', () => {
  assert.equal(commitGuard('git commit -m x').needsHooks, true);
  assert.equal(commitGuard('git push origin feature/x').needsHooks, true);
  assert.equal(commitGuard('git status').needsHooks, false);
});

cases(commit, [
  // ordinary work
  ['allow', 'git status'],
  ['allow', 'git commit -m "fix -n thing"'],
  ['allow', 'git commit -qam "msg"'],
  ["allow", "git commit -m 'a' --amend"],
  ['allow', 'git log --grep commit -n 3'],
  ['allow', 'git show HEAD -n 1 -- commit'],
  ['allow', 'git commit -qm setup && sed -n 1p f'],
  ['allow', 'git -c user.name=x commit -m x'],
  ['allow', 'git push -n origin feature/x'],
  ['allow', 'git push -u origin feature/x'],
  ['allow', 'git push --verbose origin feature/x'],
  ['allow', 'git config core.hooksPath .githooks'],
  ['allow', 'git config core.hooksPath ".githooks"'],
  ['allow', 'git config --get core.hooksPath'],
  ['allow', 'git log -1 --format=%s | grep -- --no-verify'],
  // messages and searches may mention the guarded things
  ['allow', 'git commit -q -m "Fix\n\n- block --no-verify inside sub-shells and core.hooksPath overrides"'],
  ['allow', "git commit -m 'mention git config core.hooksPath /x and -c core.hooksPath in prose'"],
  ['allow', 'git commit -m "docs: block CLAUDECODE= tampering"'],
  ['allow', 'grep -rn "unset CLAUDECODE" .claude'],
  ['allow', 'git commit -m "note: GIT_CONFIG_COUNT injection is blocked"'],
  ['allow', 'echo $env:CLAUDECODE'],
  // heredoc bodies are data, unless fed to a shell
  ['allow', "git commit -F - <<'EOF'\nfix: unset CLAUDECODE is blocked now\nEOF"],
  ['allow', "cat > notes.md <<'EOF'\ngit push --no-verify origin dev\nGIT_CONFIG_COUNT=1 git commit -m x\nEOF"],
  ['block', "bash <<'EOF'\ngit push --no-verify origin dev\nEOF"],
  // skipping the hooks
  ['block', 'git commit --no-verify -m x'],
  ['block', 'git commit --no-verif -m x'],
  ['block', 'git add . && git commit -nm "x"'],
  ['block', 'git -C . commit -n -m x'],
  ['block', 'git push --no-verify origin HEAD:main'],
  ['block', 'git push --no-veri origin dev'],
  ['block', 'bash -c "git commit --no-verify -m x"'],
  ['block', "bash -c 'git commit -n -m \"x\"'"],
  ['block', 'bash -lc "git commit --no-verify -m x"'],
  ['block', 'sh -ec "git push --no-verify origin dev"'],
  ['block', 'eval "git push --no-verify origin dev"'],
  // moving or removing core.hooksPath
  ['block', 'git -c core.hooksPath=/dev/null commit -m x'],
  ['block', 'git -c "core.hooksPath=/x" commit -m y'],
  ['block', 'git config core.hooksPath /tmp/x && git commit -m y'],
  ['block', 'git config core.hooksPath "/tmp/x"'],
  ['block', 'git config --unset core.hooksPath'],
  ['block', 'git config unset core.hooksPath'],
  ['block', 'git config --remove-section core && git push origin feat'],
  ['block', 'GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=core.hooksPath GIT_CONFIG_VALUE_0=/x git push'],
  ['block', 'export GIT_CONFIG_PARAMETERS="x"; git commit -m y'],
  ['block', "$env:GIT_CONFIG_COUNT=1; $env:GIT_CONFIG_KEY_0='core.hooksPath'; $env:GIT_CONFIG_VALUE_0='nul'; git commit -m x"],
  ['block', 'Set-Item env:GIT_CONFIG_COUNT 1; git commit -m x'],
  ['block', "[Environment]::SetEnvironmentVariable('GIT_CONFIG_COUNT', '1'); git commit -m x"],
  // clearing the Claude Code marker
  ['block', 'CLAUDECODE= git push origin main'],
  ['block', 'env -u CLAUDECODE git commit -m x'],
  ['block', 'env --unset=CLAUDECODE git push origin main'],
  ["block", "env 'CLAUDECODE=' git push"],
  ['block', 'env -u "CLAUDECODE" git commit -m x'],
  ['block', 'env -i PATH=/usr/bin git push origin main'],
  ['block', 'unset CLAUDECODE; git push origin main'],
  ['block', '$env:CLAUDECODE = ""; git push origin main'],
  ['block', 'Remove-Item env:CLAUDECODE; git commit -m x'],
  ["block", "[Environment]::SetEnvironmentVariable('CLAUDECODE', $null)"],
]);

// branch-guard: merges only into dev. PR 1 targets dev, PR 2 targets main, anything else is unknown.
const fakeBase = (target) => ({ 1: 'dev', 2: 'main', undefined: 'dev' })[target] ?? null;
const branch = (command) => branchGuard(command, fakeBase);

cases(branch, [
  ['allow', 'gh pr merge 1 --squash'],
  ['allow', 'gh pr merge --squash'],
  ['allow', 'gh pr merge 1 --merge --subject "Merge setup into dev"'],
  ['allow', 'gh pr edit 1 --base dev'],
  ['allow', 'gh pr edit 1 --title "x"'],
  ['allow', 'gh pr view 1'],
  ['allow', 'gh pr list --search merge'],
  ['allow', 'gh api repos/mhfarrell/promoq/pulls/1'],
  ['allow', 'gh api -X PATCH repos/o/r/pulls/3 -f base=dev'],
  ["allow", "gh api graphql -f query='{repository(owner:\"o\",name:\"r\"){pullRequest(number:3){baseRefName}}}'"],
  // messages and docs may mention the guarded commands
  ['allow', 'git commit -m "gh pr merge docs"'],
  ['allow', 'git commit -m "note: gh pr merge must not share a command with gh api"'],
  ["allow", "node -e 'console.log(\"gh api -X PATCH repos/o/r/pulls/3 -f base=main\")'"],
  ['allow', "cat > notes.md <<'EOF'\ngh pr merge 2\ngh pr checks 1 && gh pr merge 1 --squash\nEOF"],
  ['allow', "gh pr create --base dev --body-file - <<'EOF'\nThen run:\ngh pr merge 2\nEOF"],
  ['allow', 'gh api repos/o/r/pulls/1/merge'],
  ['block', "sh <<'EOF'\ngh pr merge 2\nEOF"],
  ['block', 'gh api repos/o/r/pulls/1/merge -f merge_method=squash'],
  ['block', 'gh api --method=PUT repos/o/r/pulls/1/merge'],
  // merges outside dev
  ['block', 'gh pr merge 2'],
  ['block', 'gh pr merge 999999'],
  ['block', 'gh pr merge 1 --auto --squash'],
  ['block', 'bash -c "gh pr merge 2"'],
  ['block', 'bash -lc "gh pr merge 2"'],
  ["block", "pwsh -c 'gh pr merge 1 --auto'"],
  // re-targeting
  ['block', 'gh pr edit 1 --base main'],
  ['block', 'gh pr edit 1 --base=main'],
  ['block', 'gh pr edit 1 --base main && gh pr merge 1'],
  ['block', 'gh pr edit 1 --title x && gh pr merge 1'],
  ['block', 'gh api -X PATCH repos/o/r/pulls/7 -f base=main'],
  ['block', 'gh api -X PATCH repos/o/r/pulls/3 --field=base=main'],
  ['block', 'gh api -X PATCH repos/o/r/pulls/7 -f base=main && gh pr merge 1 --squash'],
  ['block', 'gh api graphql -f query="mutation { updatePullRequest(input:{pullRequestId:\\"x\\", baseRefName:\\"main\\"}) { clientMutationId } }"'],
  // API merges
  ['block', 'gh api -X PUT repos/o/r/pulls/1/merge'],
  ['block', 'gh api -X PUT "repos/o/r/pulls/$PR/merge"'],
  ['block', 'gh api graphql -f query="mutation { mergePullRequest(input:{pullRequestId:\\"x\\"}) { clientMutationId } }"'],
]);
