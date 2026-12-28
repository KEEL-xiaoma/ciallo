import { test } from 'node:test';
import assert from 'node:assert/strict';
import { DatabaseSync } from 'node:sqlite';
import { runInNewContext } from 'node:vm';
import { apply, inspect, restore, script, stock, managed, stopAuto, undoAll, autoState, reportStatus } from '../lib.mjs';

import { siteSQL } from '../site.mjs';
import { verify, verdict } from '../verify.mjs';

const root = 'https://lacanien.com';
const codex = (url = root + '/v1') =>
  'model_provider = "custom"\n[features]\nx = true\n[model_providers.custom]\nbase_url = "' + url + '"';
function load(base) {
  // Only the checked-in JS expression runs here, never code from the database.
  return runInNewContext(script.replaceAll('{{baseUrl}}', base).replaceAll('{{apiKey}}', 'fixture'), {},
    { timeout: 1000, contextCodeGeneration: { strings: false, wasm: false } });
}

test('base URLs resolve to exactly one /v1 and keep the selected origin', () => {
  for (const suffix of ['', '/', '/v1', '/v1/', '/V1///']) {
    const { request } = load(root + suffix);
    assert.equal(request.url, root + '/v1/usage');
    assert.equal(request.method, 'GET');
    assert.equal(request.headers.Authorization, 'Bearer fixture');
    assert.equal(Object.keys(request.headers).length, 1);
  }
  for (const wrong of ['https://example.invalid/v1', 'https://lacanien.com.evil.invalid/v1', 'http://lacanien.com',
    'https://lacanien.com@evil.invalid', 'https://lacanien.com/v1?key=secret', 'https://lacanien.com:5000/v1']) {
    assert.throws(() => load(wrong), /Lacanien/);
  }
});

test('reads zero, negative amounts and nested quota without fabricating a balance', () => {
  const { extractor } = load(root);
  for (const [data, expected, unit] of [
    [{ remaining: 0, balance: 42 }, 0, 'USD'],
    [{ remaining: ' 12.40 ', unit: ' CNY ' }, 12.4, 'CNY'],
    [{ remaining: null, quota: { remaining: 2, unit: 'EUR' }, balance: 3 }, 2, 'EUR'],
    [{ balance: -0.25, unit: '' }, -0.25, 'USD'],
    [{ balance: '0', isValid: true }, 0, 'USD']
  ]) {
    assert.deepEqual({ ...extractor(data) }, { isValid: true, remaining: expected, unit });
  }
  for (const raw of [NaN, Infinity, null, undefined, [], {}, '', ' ', '0x00', true, 'NaN', '1,2']) {
    assert.throws(() => extractor({ balance: raw }), /有效余额/);
  }
  for (const data of [{ is_active: false }, { isValid: false }, { is_active: 0 }]) {
    assert.equal(extractor(data).isValid, false);
  }
});

test('strict opt-in by application, HTTPS origin, endpoint and active TOML section', () => {
  const db = new DatabaseSync(':memory:');
  const predicate = db.prepare('SELECT ' + siteSQL() +
    " AS ok FROM (SELECT ? AS app_type, ? AS settings_config, NULL AS category, '{}' AS meta) p");
  const matchesSite = ({ app_type, toml, base, second }) => !!predicate.get(app_type,
    JSON.stringify({config:toml,baseURL:base,options:{baseURL:second}})).ok;
  const ok = toml => matchesSite({ app_type: 'codex', toml });
  assert.equal(ok(codex()), true);
  assert.equal(ok(codex(root + '/').replaceAll('"', "'") + '  # test'), true);
  for (const bad of ['http://lacanien.com', root + '.example.org', root + '@example.org',
    root + ':8443/v1', root + '/v1?key=x', root + '/bad#site', 'https://sub.lacanien.com']) {
    assert.equal(ok(codex(bad)), false);
  }
  assert.equal(ok(codex() + '\nbase_url="' + root + '"'), false);
  assert.equal(ok(codex().replace('custom]', 'other]')), false);
  assert.equal(ok(codex() + '\nnote="""untrusted"""'), false);
  assert.equal(matchesSite({ app_type: 'dsh', base: root, second: root + '.invalid' }), false);
  assert.equal(matchesSite({ app_type: 'claude', toml: codex() }), false);
  assert.equal(ok(codex(root + '/v1beta/openai')), true);
  db.close();
});

function fixture(t) {
  const db = new DatabaseSync(':memory:');
  t.after(() => db.close());
  db.exec("PRAGMA trusted_schema=OFF; CREATE TABLE providers(id TEXT,app_type TEXT,name TEXT," +
    "settings_config TEXT,meta TEXT,is_current INTEGER,category TEXT,PRIMARY KEY(id,app_type))");
  const insert = db.prepare('INSERT INTO providers VALUES (?,?,?,?,?,?,NULL)');
  function add(id, app, overrides = {}, base = root, live = 0) {
    const u = { enabled: true, language: 'javascript', code: stock[0], timeout: 10,
      templateType: 'general', autoQueryInterval: 5, ...overrides };
    const settings = app === 'dsh' ? { baseURL: base, options: { baseURL: base, apiKey: 'private-test' } } :
      { config: codex(base), auth: { OPENAI_API_KEY: 'private-test' } };
    insert.run(id, app, 'same name', JSON.stringify(settings),
      JSON.stringify({ independent: { x: true }, usage_script: u, apiFormat: 'responses' }), live);
  }
  add('a', 'codex');
  add('b', 'codex', { code: stock[1].replaceAll('\n', '\r\n') });
  add('a', 'dsh');
  add('c', 'codex', { code: '/* retained */' + stock[0] }, root, 1);
  add('d', 'codex', { enabled: false });
  add('e', 'codex', { apiKey: 'private-test' });
  add('f', 'codex', {}, 'https://lacanien.com.invalid');
  add('g', 'other');
  add('h', 'codex', { templateType: 'custom' });
  add('i', 'codex', { baseUrl: 'https://example.invalid' });
  insert.run('j', 'codex', 'broken', '{', '{', 0);
  insert.run('k', 'codex', 'no script', JSON.stringify({ config: codex() }), '{}', 0);
  return db;
}

const snapshot = db => db.prepare('SELECT * FROM providers ORDER BY rowid').all();
test('an unchanged script re-tagged general is visible but never re-adopted or overwritten', t => {
  const db = fixture(t);
  apply(db, 'all', () => {}, true);
  db.exec("UPDATE providers SET meta=json_set(meta,'$.usage_script.templateType','general') WHERE app_type='dsh'");
  const before = snapshot(db);
  const [row] = inspect(db, 'dsh');
  assert.equal(row.status, 'custom');
  assert.equal(reportStatus(row), 'retagged');
  assert.equal(apply(db, 'all', assert.fail, true), 0);
  assert.equal(autoState(db), 'on');
  assert.deepEqual(snapshot(db), before);
  const u = JSON.parse(row.usage);
  for (const change of [{enabled:false}, {code:u.code+' '}, {apiKey:'fixture'},
    {templateType:'custom'}, {language:'other'}]) {
    assert.equal(reportStatus({...row,usage:JSON.stringify({...u, ...change})}), 'custom');
  }
  undoAll(db);
  assert.equal(inspect(db,'dsh')[0].usage, row.usage);
});
test('only exact enabled templates change, backup is minimal, repeated installs do nothing', t => {
  const db = fixture(t), before = snapshot(db);
  const expected = inspect(db,'codex').filter(r => r.status === 'repair').map(r => r.id);
  assert.deepEqual(expected, ['a', 'b']);
  let backup;
  assert.equal(apply(db, 'codex', data => { backup = data; }), 3);
  assert.ok(!JSON.stringify(backup).includes('private-test'));
  assert.ok(!JSON.stringify(backup).includes('same name'));
  assert.equal(apply(db, 'codex', () => assert.fail('unexpected backup')), 0);
  const after = snapshot(db);
  assert.deepEqual(after.slice(2,-1), before.slice(2,-1));
  assert.equal(JSON.parse(after.at(-1).meta).usage_script.code, managed('absent'));
  for (const i of [0, 1]) {
    const original = JSON.parse(before[i].meta);
    original.usage_script.code = managed('stock' + i);
    delete original.usage_script.templateType;
    assert.deepEqual(JSON.parse(after[i].meta), original);
    assert.deepEqual({ ...after[i], meta: '' }, { ...before[i], meta: '' });
  }
  assert.equal(restore(db, backup), 3);
  assert.deepEqual(snapshot(db).at(-1), before.at(-1));
  const data = r => ({ ...r, meta: JSON.parse(r.meta) });
  assert.deepEqual(snapshot(db).slice(0, 2).map(data), before.slice(0, 2).map(data));
});

test('DeepSeek Harness can be selected separately and is isolated by compound key', t => {
  const db = fixture(t), before = snapshot(db);
  let saved;
  assert.equal(apply(db, 'dsh', data => { saved = data; }), 1);
  assert.deepEqual(snapshot(db).slice(0, 2), before.slice(0, 2));
  assert.equal(restore(db, saved), 1);
  assert.equal(apply(db, 'all', () => {}), 4);
  assert.throws(() => inspect(db, 'unrecognized'), /参数/);
});

test('backup failures and SQL failures roll the entire batch back', t => {
  const db = fixture(t), before = snapshot(db);
  assert.throws(() => apply(db, 'codex', () => { throw new Error('disk full'); }), /disk full/);
  assert.deepEqual(snapshot(db), before);
  db.exec("CREATE TRIGGER stop_second BEFORE UPDATE ON providers WHEN OLD.id='b' " +
    "BEGIN SELECT RAISE(ABORT,'test error'); END");
  assert.throws(() => apply(db, 'codex', () => {}), /test error/);
  assert.deepEqual(snapshot(db), before);
});

test('rollback refuses modified accounts or tampered scripts and preserves later interval edits', t => {
  const db = fixture(t);
  let saved;
  apply(db, 'codex', data => { saved = data; });
  const invalid = structuredClone(saved);
  invalid.records[1].code = 'untrusted code';
  const before = snapshot(db);
  assert.throws(() => restore(db, invalid), /未覆盖/);
  assert.deepEqual(snapshot(db), before);
  db.exec("UPDATE providers SET meta=json_set(meta,'$.usage_script.autoQueryInterval',22) WHERE id='b'");
  restore(db, saved);
  assert.equal(JSON.parse(snapshot(db)[1].meta).usage_script.autoQueryInterval, 22);
  apply(db, 'codex', data => { saved = data; });
  db.exec("UPDATE providers SET meta=json_set(meta,'$.usage_script.code','custom') WHERE id='b'");
  const edited = snapshot(db);
  assert.throws(() => restore(db, saved), /未覆盖/);
  assert.deepEqual(snapshot(db), edited);
});

test('automatic rules survive re-entry and recognize existing, newly added and edited accounts', t => {
  const db = fixture(t);
  db.exec('PRAGMA recursive_triggers=ON');
  assert.equal(autoState(db), 'off');
  assert.equal(apply(db, 'all', () => {}, true), 4);
  assert.equal(autoState(db), 'on');
  assert.equal(apply(db, 'all', () => assert.fail('redundant backup'), true), 0);
  const add = db.prepare("INSERT INTO providers(id,name,app_type,settings_config,meta,category) VALUES(?,?,?,?,?,?)");
  const get = id => JSON.parse(db.prepare('SELECT meta FROM providers WHERE id=?').get(id).meta);
  const configs = [
    ['codex', { config: codex() }],
    ['dsh', { baseURL: root + '/v1', options: { baseURL: root + '/v1' } }],
    ['opencode', { options: { baseURL: root + '/v1' } }],
    ['gemini', { env: { GOOGLE_GEMINI_BASE_URL: root } }],
    ['qoder', { baseUrl: root + '/' }],
    ['claude', { env: { ANTHROPIC_BASE_URL: root + '/anthropic' } }]
  ];
  for (const [app, config] of configs) {
    add.run(app, 'any-name', app, JSON.stringify(config), '{"example":18}', null);
    assert.equal(get(app).usage_script.code, managed('absent'));
    assert.equal(get(app).example, 18);
    assert.equal(get(app).usage_script.autoQueryInterval, 30);
  }
  add.run('previously-empty', '', 'qoder', JSON.stringify({baseUrl:root}), '{"usage_script":null}', null);
  assert.equal(get('previously-empty').usage_script.code, managed('null'));
  const disabled = '{"usage_script":{"enabled":false}}';
  add.run('opt-out', 'test', 'qoder', JSON.stringify({baseUrl:root}), disabled, null);
  assert.deepEqual(get('opt-out'), JSON.parse(disabled));
  const existing = '{"usage_script":{"enabled":true,"code":"protected","language":"javascript"}}';
  add.run('protected', 'test', 'qoder', JSON.stringify({baseUrl:root}), existing, null);
  assert.deepEqual(get('protected'), JSON.parse(existing));
  const cfg = JSON.stringify({ baseUrl:root });
  add.run('official', '', 'qoder', cfg, '{}', 'official');
  assert.deepEqual(get('official'), {});
  add.run('other', '', 'qoder', JSON.stringify({baseUrl:root + '.example.org'}), '{}', null);
  assert.deepEqual(get('other'), {});
  db.prepare("UPDATE providers SET settings_config=? WHERE id='other'").run(cfg);
  assert.equal(get('other').usage_script.code, managed('absent'));
  add.run('invalid', '', 'opencode', '{', 'bad json', null);
  add.run('invalid-meta', '', 'qoder', cfg, 'bad json', null);
  add.run('private', '', 'qoder', JSON.stringify({baseUrl:'https://other.invalid', website_url:root}), '{}', null);
  assert.deepEqual(get('private'), {});
  db.exec("UPDATE providers SET meta=json_set(meta,'$.usage_script.enabled',json('false')) WHERE id='qoder'");
  assert.equal(get('qoder').usage_script.enabled,false);
  stopAuto(db);
  assert.equal(autoState(db),'off');
  add.run('stopped', '', 'qoder', cfg, '{}', null);
  assert.deepEqual(get('stopped'), {});
  assert.equal(undoAll(db), 11);
  assert.deepEqual(get('previously-empty'), {usage_script:null});
  assert.deepEqual(get('other'), {});
  assert.equal(get('qoder').usage_script.enabled,false);
  assert.equal(db.prepare('PRAGMA integrity_check').get().integrity_check, 'ok');
});

test('unrecognized schema objects or user changes never get overwritten', t => {
  const db = fixture(t);
  db.exec('CREATE TRIGGER ccsu_lacanien_v1_insert AFTER INSERT ON providers BEGIN SELECT 1; END');
  const before = snapshot(db);
  assert.throws(() => apply(db, 'all', () => {}, true), /同名/);
  assert.deepEqual(snapshot(db), before);
  assert.throws(() => stopAuto(db), /同名/);
});

test('changing away from the site detaches injected queries and pauses previous generic ones', t => {
  const db = fixture(t);
  db.exec('PRAGMA recursive_triggers=ON');
  apply(db, 'all', () => {}, true);
  const change = db.prepare("UPDATE providers SET settings_config=? WHERE id=? AND app_type='codex'");
  for (const id of ['a', 'k', 'c']) change.run(JSON.stringify({config:codex('https://example.invalid')}), id);
  const info = id => JSON.parse(db.prepare("SELECT meta FROM providers WHERE id=? AND app_type='codex'").get(id).meta);
  assert.equal(info('a').usage_script.enabled, false);
  assert.equal(info('a').usage_script.code, stock[0]);
  assert.equal(info('k').usage_script, undefined);
  assert.equal(info('c').usage_script.code, '/* retained */' + stock[0]);
  change.run(JSON.stringify({config:codex()}), 'k');
  assert.equal(info('k').usage_script.code, managed('absent'));
});

test('verification groups duplicate keys, skips external hosts and never emits balances or keys', async t => {
  const db = fixture(t);
  let calls = 0;
  const result = await verify(db, async key => {
    assert.equal(key, 'private-test');
    calls++;
    return verdict(200, '{"remaining":12.3456}');
  });
  assert.equal(calls, 1);
  assert.equal(result.unique, 1);
  assert.ok(!JSON.stringify(result).includes('private-test'));
  assert.ok(!JSON.stringify(result).includes('12.3456'));
  assert.ok(result.report.every(r => ['codex','dsh'].includes(r.app)));
  assert.equal(verdict(401, 'private body'), 'HTTP 401');
  assert.equal(verdict(301, 'redirect'), 'HTTP 301');
  assert.equal(verdict(200, 'not json'), '无有效余额数据');
  assert.equal(verdict(200, '{"isValid":false,"remaining":0}'), '账户或密钥不可用');
  assert.equal(verdict(200, '{"remaining":0}'), '已核实');
});

test('live verification also checks raw TOML and rejects whitespace embedded inside a domain', async t => {
  const db = fixture(t);
  db.prepare('INSERT INTO providers VALUES (?,?,?,?,?,?,NULL)').run('confusing', 'codex', 'irrelevant',
    JSON.stringify({ config: codex('https://laca nien.com/v1'), auth: {OPENAI_API_KEY: 'never-send-this'} }), '{}', 0);
  const result = await verify(db, async key => {
    assert.equal(key, 'private-test');
    return '已核实';
  });
  assert.equal(result.unique, 1);
});
