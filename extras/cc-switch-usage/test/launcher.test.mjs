import { test } from 'node:test';
import assert from 'node:assert/strict';
import { DatabaseSync } from 'node:sqlite';
import { copyFileSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { randomUUID } from 'node:crypto';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../../../', import.meta.url));
const command = 'CC-Switch.cmd';
const windows = { skip: process.platform !== 'win32' };
const work = () => join(root, '.build', 'tests', '虚构用户 ' + randomUUID());

function fixture(home) {
  const folder = join(home, '.cc-switch');
  mkdirSync(folder, { recursive: true });
  const file = join(folder, 'cc-switch.db');
  const db = new DatabaseSync(file);
  try {
    db.exec('PRAGMA journal_mode=MEMORY; CREATE TABLE providers(id TEXT,app_type TEXT,name TEXT, ' +
      'settings_config TEXT,meta TEXT,is_current INTEGER,category TEXT,PRIMARY KEY(id,app_type))');
    db.prepare('INSERT INTO providers VALUES (?,?,?,?,?,0,NULL)').run('private-id', 'dsh', 'private-alias',
      JSON.stringify({baseURL:'https://lacanien.com/v1', apiKey:'private-value'}), '{}');
  } finally { db.close(); }
  return file;
}

function run(home, dir, keys, expected = 0) {
  const env = { ...process.env, USERPROFILE:home, HOME:home };
  for (const key of Object.keys(env)) if (key.toLowerCase() === 'path') delete env[key];
  env.Path = dirname(process.execPath) + ';' + join(process.env.SystemRoot, 'System32');
  const result = spawnSync(join(process.env.SystemRoot,'System32','cmd.exe'),
    ['/d', '/c', command + ' --quiet'], { cwd:dir, env, windowsHide:true, input:keys, timeout:15000, encoding:'utf8' });
  assert.ifError(result.error);
  assert.equal(result.status, expected, result.stdout + result.stderr);
  return result.stdout;
}

test('summary is private, exit and details keep the database byte-for-byte identical', windows, () => {
  const home = work(), file = fixture(home), before = readFileSync(file);
  for (const key of ['0', '1']) {
    const out = run(home,root,key);
    assert.match(out, /匹配 Lacanien 配置 1 条/);
    assert.equal(out.includes('private-alias'), key === '1');
    assert.doesNotMatch(out, /private-value|private-id|虚构用户/);
    assert.deepEqual(readFileSync(file), before);
    assert.deepEqual(readdirSync(dirname(file)), ['cc-switch.db']);
  }
});

// Replace both actions with inert spies. Even if the guard regresses, a
// confirmation test cannot perform a live request or open the user's DB.
test('five choices require consent, cancellation does nothing, Y invokes exactly the selected action', windows, () => {
  const home = work(), tool = join(home,'extras','cc-switch-usage');
  mkdirSync(tool,{recursive:true});
  copyFileSync(join(root,command),join(home,command));
  for (const name of ['usage','verify']) {
    writeFileSync(join(tool,name+'.mjs'), "console.log('ACTION " + name + " '+process.argv.slice(2).join(' '));");
  }
  const calls = ['usage auto --summary','usage apply --summary','verify --live','usage stop --summary','usage undo --summary'];
  for (let i=0;i<calls.length;i++) {
    for (const confirm of ['N','Y']) {
      const out = run(home, home, String(i+2) + confirm);
      const actions = out.split(/\r?\n/).filter(line => line.startsWith('ACTION ')).map(s => s.trim());
      assert.deepEqual(actions,['ACTION usage check --summary', ...(confirm === 'Y' ? ['ACTION '+calls[i]] : [])]);
    }
  }
});

test('a mismatched portable runtime stops before first access, even with Node on PATH', windows, () => {
  const home = work(), tool = join(home,'extras','cc-switch-usage');
  mkdirSync(tool,{recursive:true});
  mkdirSync(join(home,'runtime'));
  copyFileSync(join(root,command),join(home,command));
  writeFileSync(join(tool,'usage.mjs'), "console.log('UNEXPECTED');");
  writeFileSync(join(home,'runtime','node.exe'), 'intentionally invalid test data');
  const out = run(home,home,'0',1);
  assert.match(out,/未通过 SHA-256/);
  assert.doesNotMatch(out,/UNEXPECTED/);
});
