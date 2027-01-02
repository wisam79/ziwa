import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { auditSkills } from '../audit/audit-skills.mjs';

function check(t, text, indexed = true) {
  const root = mkdtempSync(join(tmpdir(), 'ziwa-skills-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  const folder = join(root, '.agents', 'skills', 'demo-skill');
  mkdirSync(folder, { recursive: true });
  writeFileSync(join(root, 'AGENTS.md'), '[index](.agents/AGENTS.md)');
  writeFileSync(join(root, '.agents', 'AGENTS.md'), indexed ? '[demo](skills/demo-skill/SKILL.md)' : '');
  if (text !== null) writeFileSync(join(folder, 'SKILL.md'), text);
  const errors = [];
  assert.equal(auditSkills(root, errors), 1);
  return errors.join('\n');
}

const skill = (description) => `---\nname: demo-skill\ndescription: ${description}\n---\n# إرشادات`;

test('skill audit accepts plain Arabic and folded multiline descriptions on Windows', (t) => {
  assert.equal(check(t, skill('استخدمها لاختبارات الطباعة')), '');
  assert.equal(check(t, skill('>-\n  سطر أول\n  سطر ثان').replaceAll('\n', '\r\n')), '');
});

test('skill audit rejects missing files, malformed headers and empty bodies', (t) => {
  assert.match(check(t, null), /SKILL.md/);
  assert.match(check(t, 'name: demo-skill'), /ترويسة/);
  assert.match(check(t, skill('description').split('#')[0]), /محتوى/);
});

test('skill audit rejects mismatches, empty descriptions and missing index links', (t) => {
  assert.match(check(t, skill('description').replace('demo-skill', 'other')), /name/);
  for (const value of ['""', '>-\n  ', '# empty', 'null']) {
    assert.match(check(t, skill(value)), /description/);
  }
  assert.match(check(t, skill('description'), false), /AGENTS.md/);
});
