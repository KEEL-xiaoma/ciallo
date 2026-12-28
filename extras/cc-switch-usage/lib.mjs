import { apps, siteSQL, sqlText } from './site.mjs';
import { readFileSync } from 'node:fs';
import { createHash } from 'node:crypto';

export const script = readFileSync(new URL('./providers/lacanien.js', import.meta.url), 'utf8').trim();

// Compare the whole stock script. A URL match alone would also hit custom
// headers, hand-written extractors and scripts with embedded credentials.
export const stock = [
  '({\n  request: {\n    url: "{{baseUrl}}/user/balance",\n    method: "GET",\n    headers: {\n      "Authorization": "Bearer {{apiKey}}",\n      "User-Agent": "cc-switch/1.0"\n    }\n  },\n  extractor: function(response) {\n    return {\n      isValid: response.is_active || true,\n      remaining: response.balance,\n      unit: "USD"\n    };\n  }\n})',
  '({\n  request: {\n    url: "{{baseUrl}}/user/balance",\n    method: "GET",\n    headers: {\n      Authorization: "Bearer {{apiKey}}",\n      "User-Agent": "cc-switch/1.0",\n    },\n  },\n  extractor: function (response) {\n    return {\n      isValid: response.is_active || true,\n      remaining: response.balance,\n      unit: "USD",\n    };\n  },\n});'
];

// Only the two known generic templates and rows without a query are eligible.
// A suffix remembers how to revert a *future* install without saving any key.
const modes = ['absent', 'null', 'stock0', 'stock1'];
const marker = '\n/* cc-switch-usage v1: ';
export const managed = mode => script + marker + mode + ' */';
const protectedKeys = ['enabled', 'language', 'code', 'timeout', 'templateType', 'autoQueryInterval', 'autoIntervalMinutes'];
const allowed = protectedKeys.map(sqlText).join(',');
const fresh = { enabled: true, language: 'javascript', timeout: 10, autoQueryInterval: 30 };
const path = "'$.usage_script'";
const normalized = s => s.replaceAll('\r\n', '\n').trim();
const modesSQL = modes.map(sqlText).join(',');
const code = (meta, key) => "json_extract(" + meta + ",'$.usage_script." + key + "')";
const kindSQL = (meta) => [
  'CASE',
  ' WHEN json_type(' + meta + ',' + path + ") IS NULL THEN 'absent'",
  ' WHEN json_type(' + meta + ',' + path + ")='null' THEN 'null'",
  ' WHEN json_type(' + meta + ',' + path + ")!='object' THEN 'custom'",
  ' WHEN json_type(' + meta + ",'$.usage_script.enabled') IS NOT 'true' THEN 'disabled'",
  ' WHEN ' + code(meta,'language') + " IS NOT 'javascript' THEN 'custom'",
  ' WHEN EXISTS (SELECT 1 FROM json_each(' + meta + ',' + path + ') WHERE key NOT IN (' + allowed + ")) THEN 'custom'",
  ' WHEN json_type(' + meta + ",'$.usage_script.templateType') IS NULL AND " + code(meta,'code') +
    ' IN (' + modes.map(m => sqlText(managed(m))).join(',') + ") THEN 'installed'",
  ' WHEN ' + code(meta,'templateType') + " IS NOT 'general' THEN 'custom'",
  ...stock.map((s, i) => ' WHEN trim(replace(' + code(meta,'code') +
    ',char(13)||char(10),char(10)),char(9)||char(10)||char(13)||char(32))=' + sqlText(s) + " THEN 'stock" + i + "'"),
  " ELSE 'custom' END"
].join('\n');
const actionable = r => modes.includes(r.mode);
// Hash of the public one-click template (2026-12-28). No user script executes.
const oneClick = 'c8117fe0449d77df0b3406ff5ed7e6a06bd71f3e9dd8ee35e98b6306f377c896';

// CC Switch can re-save "general" on an unchanged, previously installed
// script. Distinguish it in reports without weakening any write/undo guard.
export function reportStatus(row) {
  if (row.status !== 'custom') return row.status;
  const u = JSON.parse(row.usage ?? 'null');
  if (u?.enabled === true && u.language === 'javascript' && typeof u.code === 'string' &&
      u.templateType === undefined && Object.keys(u).every(k => protectedKeys.includes(k)) &&
      createHash('sha256').update(normalized(u.code)).digest('hex') === oneClick) return 'site';
  if (u?.enabled === true && u.language === 'javascript' && u.templateType === 'general' &&
      Object.keys(u).every(k => protectedKeys.includes(k)) &&
      modes.some(mode => u.code === managed(mode))) return 'retagged';
  return 'custom';
}

export function inspect(db, app = 'all') {
  if (app !== 'all' && !apps.includes(app)) throw new Error('不支持的应用参数。');
  const rows = db.prepare(
    "SELECT id, app_type AS app, name, " +
    "CASE WHEN json_type(p.meta,'$.usage_script')='object' THEN json_extract(p.meta,'$.usage_script') END AS usage, " +
    kindSQL('p.meta') + ' AS mode FROM providers p WHERE (app_type=? OR ?=\'all\') AND ' +
    siteSQL() + ' ORDER BY app_type,id'
  ).all(app, app);
  return rows.map(r => ({
    ...r, status: !actionable(r) ? r.mode : r.mode.startsWith('stock') ? 'repair' : 'add'
  }));
}

export function transaction(db, work) {
  db.exec('BEGIN IMMEDIATE');
  try {
    const result = work();
    db.exec('COMMIT');
    return result;
  } catch (error) {
    if (db.isTransaction !== false) db.exec('ROLLBACK');
    throw error;
  }
}

function installExpression(meta) {
  // Reuse JSON fields in SQLite so unrelated numbers are never rounded by JS.
  const basis = 'CASE WHEN json_type(' + meta + ',' + path + ")='object' THEN json_remove(" +
    meta + ",'$.usage_script.templateType') ELSE json_set(" + meta + ',' + path + ',json(' +
    sqlText(JSON.stringify(fresh)) + ')) END';
  return 'json_set(' + basis + ",'$.usage_script.code'," + sqlText(script + marker) +
    '||(' + kindSQL(meta) + ")||' */')";
}

function installExisting(db, app, saveBackup) {
  const targets = inspect(db, app).filter(actionable);
  if (!targets.length) return 0;
  saveBackup({
    format: 'cc-switch-usage/v1',
    records: targets.map(r => ({ id: r.id, app: r.app, mode: r.mode,
      ...(r.status === 'repair' ? { code: JSON.parse(r.usage).code } : {}) }))
  });
  const stmt = db.prepare('UPDATE providers SET meta=' + installExpression('meta') +
    ' WHERE id=? AND app_type=? AND (' + kindSQL('meta') + ')=?');
  for (const r of targets) {
    if (stmt.run(r.id, r.app, r.mode).changes !== 1) throw new Error('供应商记录已变动，已中止。');
  }
  const saved = inspect(db, app);
  for (const r of targets) {
    const after = saved.find(x => x.app === r.app && x.id === r.id);
    if (after?.status !== 'installed' || JSON.parse(after.usage).code !== managed(r.mode)) {
      throw new Error('写入后校验失败，已中止。');
    }
  }
  return targets.length;
}

// No background watcher or SQL functions supplied by Node are required.
// The condition is false for a managed script even with recursive_triggers=ON.
function rule(event) {
  const insert = event === 'insert';
  const name = 'ccsu_lacanien_v1_' + event;
  const sql = [
    'CREATE TRIGGER ' + name + ' AFTER ' + (insert ? 'INSERT' : 'UPDATE OF settings_config,meta,app_type,category') + ' ON providers',
    'WHEN CASE WHEN ' + siteSQL('NEW') + ' THEN (' + kindSQL('NEW.meta') + ') IN (' + modesSQL + ') ELSE 0 END',
    'BEGIN',
    '  UPDATE providers SET meta=' + installExpression('NEW.meta'),
    '    WHERE app_type=NEW.app_type AND id=NEW.id AND meta=NEW.meta AND settings_config=NEW.settings_config;',
    'END'
  ].join('\n');
  return { name, sql };
}
// Leaving the site must not turn a Lacanien script into a request to a
// different service. Remove only an unchanged injected query. Previously
// active stock templates are restored paused, until explicitly enabled.
function detachRule() {
  const name = 'ccsu_lacanien_v1_detach';
  const current = code('NEW.meta','code');
  const branch = m => {
    let expr;
    if (m.startsWith('stock')) {
      expr = "json_set(NEW.meta,'$.usage_script.enabled',json('false'),'$.usage_script.templateType','general'," +
        "'$.usage_script.code'," + sqlText(stock[Number(m.at(-1))]) + ")";
    } else {
      expr = m === 'null' ? "json_set(NEW.meta,'$.usage_script',NULL)" : "json_remove(NEW.meta,'$.usage_script')";
    }
    return '    WHEN ' + sqlText(managed(m)) + ' THEN ' + expr;
  };
  const sql = [
    'CREATE TRIGGER ' + name + ' AFTER UPDATE OF settings_config,app_type,category ON providers',
    'WHEN CASE WHEN ' + siteSQL('OLD') + ' AND NOT ' + siteSQL('NEW') + ' AND json_valid(NEW.meta)',
    " THEN " + current + '=' + code('OLD.meta','code') + ' AND (' + kindSQL('NEW.meta') + ")='installed' ELSE 0 END",
    'BEGIN',
    '  UPDATE providers SET meta=CASE ' + current,
    ...modes.map(branch),
    '    ELSE NEW.meta END',
    '    WHERE app_type=NEW.app_type AND id=NEW.id AND meta=NEW.meta AND settings_config=NEW.settings_config;',
    'END'
  ].join('\n');
  return { name, sql };
}
const rules = [...['insert', 'update'].map(rule), detachRule()];
function present(db, rule) {
  const existing = db.prepare("SELECT sql FROM sqlite_schema WHERE type='trigger' AND name=?").get(rule.name);
  if (existing && existing.sql !== rule.sql) throw new Error('存在同名但内容不同的规则，保留原规则。');
  return !!existing;
}
export function autoState(db) {
  const count = rules.filter(r => present(db, r)).length;
  return count === rules.length ? 'on' : count ? 'partial' : 'off';
}
export function apply(db, app, saveBackup, auto = false) {
  if (auto && app !== 'all') throw new Error('自动接入仅支持全部应用。');
  return transaction(db, () => {
    const n = installExisting(db, app, saveBackup);
    if (auto) for (const r of rules) if (!present(db, r)) db.exec(r.sql);
    return n;
  });
}
function stopRules(db) {
  // Only the exact definitions owned by this version can be removed.
  for (const r of rules) if (present(db, r)) db.exec('DROP TRIGGER ' + r.name);
}
export function stopAuto(db) {
  return transaction(db, () => stopRules(db));
}
function revert(db, r, mode, previous) {
  const u = JSON.parse(r.usage);
  if (r.status !== 'installed' || !modes.includes(mode) || u.code !== managed(mode))
    throw new Error('站点、脚本或备份已变更，未覆盖任何配置。');
  let expr;
  if (mode.startsWith('stock')) {
    const expected = stock[Number(mode.at(-1))];
    if (typeof previous !== 'string' || normalized(previous) !== expected)
      throw new Error('无法核对旧模板，未覆盖任何配置。');
    expr = "json_set(meta,'$.usage_script.code',?,'$.usage_script.templateType','general')";
  } else {
    if (Object.keys(u).length !== Object.keys(fresh).length + 1 ||
        Object.entries(fresh).some(([key, value]) => u[key] !== value))
      throw new Error('新增脚本的设置已手动调整，未覆盖任何配置。');
    expr = mode === 'null' ? "json_set(meta,'$.usage_script',NULL)" : "json_remove(meta,'$.usage_script')";
  }
  const stmt = db.prepare('UPDATE providers SET meta=' + expr +
    " WHERE id=? AND app_type=? AND json_extract(meta,'$.usage_script')=?");
  if (stmt.run(...(mode.startsWith('stock') ? [previous] : []), r.id, r.app, r.usage).changes !== 1)
    throw new Error('配置已变动，已中止。');
}
export function restore(db, backup) {
  if (backup?.format !== 'cc-switch-usage/v1' || !Array.isArray(backup.records) || !backup.records.length)
    throw new Error('无法识别备份文件。');
  return transaction(db, () => {
    stopRules(db);
    const rows = inspect(db);
    const seen = new Set();
    for (const item of backup.records) {
      const r = rows.find(x => x.id === item.id && x.app === item.app);
      if (!r || seen.has(r)) throw new Error('无法核对站点及备份，未覆盖任何配置。');
      seen.add(r);
      revert(db, r, item.mode, item.code);
    }
    return seen.size;
  });
}
export function undoAll(db) {
  return transaction(db, () => {
    stopRules(db);
    const rows = inspect(db).filter(r => r.status === 'installed');
    for (const r of rows) {
      const mode = modes.find(m => JSON.parse(r.usage).code === managed(m));
      revert(db, r, mode, stock[Number(mode.at(-1))]);
    }
    return rows.length;
  });
}
