#!/usr/bin/env node
// Stop / PreCompact / SessionEnd (incl. /clear): write a compact digest of this session's transcript to
// .claude/learn/pending/<session>.md (gitignored) for /learn to act on later. No model calls, so it costs no
// tokens; session-start mentions pending digests. Never blocks: any failure exits 0 silently.
import { mkdirSync, writeFileSync, existsSync, statSync } from 'node:fs';
import { join, basename } from 'node:path';
import { readInput, projectDir } from './lib.mjs';

try {
  const input = readInput();
  const path = input.transcript_path;
  if (path && existsSync(path) && statSync(path).size > 0) {
    const { digest } = await import('../skills/learn/digest.mjs');
    const dir = join(projectDir, '.claude', 'learn', 'pending');
    mkdirSync(dir, { recursive: true });
    writeFileSync(join(dir, `${basename(path, '.jsonl')}.md`), digest(path));
  }
} catch { /* a digest is a nice-to-have; never get in the way of stopping */ }
process.exit(0);
