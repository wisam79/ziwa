import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';

// Check the project's two frontmatter styles: plain/quoted lines and indented YAML blocks.
function field(header, name) {
  const lines = header.split(/\r?\n/);
  const keys = lines.flatMap((line, i) => line.startsWith(`${name}:`) ? [i] : []);
  if (keys.length !== 1) return '';
  const start = keys[0];
  let value = lines[start].slice(name.length + 1).trim();
  if (/^[>|][+-]?$/.test(value)) {
    const block = [];
    for (const line of lines.slice(start + 1)) {
      if (/^\S/.test(line)) break;
      block.push(line.trim());
    }
    value = block.join(' ').trim();
  }
  if (/^(?:#|~$|null$)/i.test(value)) return '';
  return value.replace(/^(['"])(.*)\1$/, '$2').trim();
}

export function auditSkills(root, errors) {
  const agents = join(root, '.agents');
  const skills = join(agents, 'skills');
  const index = join(agents, 'AGENTS.md');
  if (!existsSync(join(root, 'AGENTS.md'))) errors.push('ملف تعليمات الجذر AGENTS.md غير موجود.');
  if (!existsSync(index) || !existsSync(skills)) {
    errors.push('تعذّر إيجاد .agents/AGENTS.md أو .agents/skills.');
    return 0;
  }
  const links = readFileSync(index, 'utf8');
  const folders = readdirSync(skills, { withFileTypes: true }).filter(entry => entry.isDirectory());
  if (!folders.length) errors.push('فهرس المهارات فارغ.');
  for (const { name } of folders) {
    const rel = `skills/${name}/SKILL.md`;
    const file = join(agents, rel);
    if (!readdirSync(join(skills, name)).includes('SKILL.md') || !statSync(file).isFile()) {
      errors.push(`.agents/${rel}: ملف المهارة مفقود.`);
      continue;
    }
    const text = readFileSync(file, 'utf8');
    const header = text.match(/^---\r?\n([\s\S]*?)\r?\n---[ \t]*(?:\r?\n|$)/);
    if (!header) {
      errors.push(`.agents/${rel}: ترويسة المهارة غير موجودة أو غير مغلقة.`);
      continue;
    }
    if (name.length > 64 || !/^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(name) || field(header[1], 'name') !== name) {
      errors.push(`.agents/${rel}: يجب أن يطابق name اسم المجلد بصيغة kebab-case.`);
    }
    if (!field(header[1], 'description')) errors.push(`.agents/${rel}: يلزم description يوضح متى تُستخدم المهارة.`);
    if (!text.slice(header[0].length).trim()) errors.push(`.agents/${rel}: محتوى المهارة فارغ.`);
    if (!links.includes(`](${rel})`)) errors.push(`.agents/AGENTS.md: أضف رابط الفهرس إلى ${rel}.`);
  }
  return folders.length;
}
