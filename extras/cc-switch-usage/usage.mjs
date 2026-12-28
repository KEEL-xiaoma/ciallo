#!/usr/bin/env node
import { existsSync, mkdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { basename, dirname, join, resolve } from 'node:path';
import { randomUUID } from 'node:crypto';
import { DatabaseSync } from 'node:sqlite';
import { inspect, apply, restore, autoState, stopAuto, undoAll, reportStatus } from './lib.mjs';

const usage = [
  'node usage.mjs [check | apply] [--app 应用] [--db 路径]',
  'node usage.mjs auto | stop | undo [--db 路径]',
  'node usage.mjs restore 备份.json [--db 路径]',
  '加 --summary 只显示汇总，省略供应商名称和本机目录。',
  '默认只读检查全部应用的 Lacanien 配置。apply 只处理现有配置，auto 同时接入未来配置。',
  'stop 停止自动接入。undo 停止规则并还原本工具管理的脚本。restore 停止规则并还原指定批次。'
].join('\n');

function run(argv) {
  if (argv.includes('--help') || argv.includes('-h')) return console.log(usage);
  const action = argv[0]?.startsWith('--') ? 'check' : argv.shift() ?? 'check';
  if (!['check', 'apply', 'restore', 'auto', 'stop', 'undo'].includes(action)) throw new Error(usage);
  const file = action === 'restore' ? argv.shift() : null;
  if (action === 'restore' && (!file || file.startsWith('--'))) throw new Error(usage);
  let app = 'all', path = join(homedir(), '.cc-switch', 'cc-switch.db'), summary = false;
  const seen = new Set();
  while (argv.length) {
    const key = argv.shift();
    if (key === '--summary' && !summary) { summary = true; continue; }
    const value = argv.shift();
    if (!value || value.startsWith('--') || seen.has(key)) throw new Error(usage);
    seen.add(key);
    if (key === '--db') path = resolve(value);
    else if (key === '--app' && ['check','apply'].includes(action)) app = value;
    else throw new Error(usage);
  }
  if (!existsSync(path) || !statSync(path).isFile()) throw new Error('找不到 CC Switch 数据库。请先打开 CC Switch 并配置供应商。自定义位置可用 --db 指定。');
  const db = new DatabaseSync(path, { readOnly: action === 'check' });
  try {
    db.exec('PRAGMA busy_timeout=4000; PRAGMA trusted_schema=OFF;');
    if (action === 'stop') {
      stopAuto(db);
      return console.log('已停止自动接入，现有额度脚本保留。');
    }
    if (action === 'undo') {
      const n = undoAll(db);
      return console.log('已停止自动接入并还原 %d 条受管理的配置。', n);
    }
    if (file) {
      if (statSync(file).size > 4 * 1024 * 1024) throw new Error('备份文件过大。');
      const data = JSON.parse(readFileSync(file, 'utf8'));
      const n = restore(db, data);
      console.log('已还原 %d 个额度脚本。备份文件继续保留。', n);
      return;
    }
    const rows = inspect(db, app);
    const label = { add: '待接入', repair: '待修复', custom: '保留已有脚本', installed: '已安装',
      retagged: '已接入 · 带通用模板标记，保留当前设置', site: '站点一键接入模板 · 保留原设置',
      disabled: '保留停用状态' };
    if (summary) {
      const totals = new Map();
      for (const row of rows) {
        const category = reportStatus(row);
        totals.set(category, (totals.get(category) || 0) + 1);
      }
      console.log('匹配 Lacanien 配置 %d 条。', rows.length);
      for (const [key, n] of totals) console.log('  %d 条  %s', n, label[key]);
      if (!rows.length) console.log('请先确认供应商 API 地址是 https://lacanien.com 或其 API 路径。');
    } else for (const row of rows) {
      const name = String(row.name ?? '').replace(/[\p{Cc}\p{Cf}]/gu, '').replace(/sk-[\w-]+/gi, '[隐藏]').slice(0, 80);
      console.log('[%s] %s  ·  %s', row.app, name, label[reportStatus(row)]);
    }
    const count = rows.filter(r => r.status === 'repair' || r.status === 'add').length;
    const state = { on: '已开启', partial: '规则不完整', off: '未开启' };
    if (action === 'check') return console.log('只读检查完成。待处理 %d 个，自动接入%s。', count, state[autoState(db)]);
    if (!count && action !== 'auto') return console.log('无需修改。');
    const n = apply(db, app, data => {
      const dir = join(dirname(path), 'cc-switch-usage-backups');
      mkdirSync(dir, { recursive: true, mode: 0o700 });
      const dest = join(dir, new Date().toISOString().replace(/[:.]/g, '-') + '-' + randomUUID() + '.json');
      const json = JSON.stringify(data, null, 2) + '\n';
      writeFileSync(dest, json, { flag: 'wx', mode: 0o600, flush: true });
      if (readFileSync(dest, 'utf8') !== json) throw new Error('备份校验失败。');
      console.log('原脚本已备份到 %s', summary ? 'cc-switch-usage-backups/' + basename(dest) : dest);
    }, action === 'auto');
    console.log('已更新并核对 %d 个额度脚本，自动接入%s。', n, state[autoState(db)]);
  } finally {
    db.close();
  }
}

try {
  run(process.argv.slice(2));
} catch (error) {
  const detail = error instanceof SyntaxError ? '备份或配置格式错误。' :
    error.code ? '操作失败 (' + error.code + ')。请检查文件路径、数据库权限或占用情况。' : error.message;
  console.error(detail);
  process.exitCode = 1;
}
