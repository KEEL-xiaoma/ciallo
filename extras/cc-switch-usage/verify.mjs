#!/usr/bin/env node
import { DatabaseSync } from 'node:sqlite';
import { runInNewContext } from 'node:vm';
import { get } from 'node:https';
import { homedir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { credentialSQL, siteSQL } from './site.mjs';
import { script } from './lib.mjs';

// Evaluate only the repository template. Never run database scripts here.
const template = runInNewContext(script.replaceAll('{{baseUrl}}', 'https://lacanien.com/v1'), {},
  { timeout: 1000, contextCodeGeneration: { strings: false, wasm: false } });
const endpoint = 'https://lacanien.com/v1/usage';
if (template.request.url !== endpoint || template.request.method !== 'GET') throw new Error('unexpected endpoint');

export function verdict(status, body) {
  if (status !== 200) return 'HTTP ' + status;
  try {
    const data = template.extractor(JSON.parse(body));
    if (data.isValid !== true) return '账户或密钥不可用';
    return Number.isFinite(data.remaining) ? '已核实' : '余额字段无效';
  } catch {
    return '无有效余额数据';
  }
}

function query(key) {
  return new Promise(resolve => {
    // node:https never follows redirects. Never log response bodies or keys.
    const req = get(endpoint, {
      signal: AbortSignal.timeout(12000),
      headers: { Authorization: 'Bearer ' + key, Accept: 'application/json' }
    }, res => {
      let raw = '';
      res.setEncoding('utf8');
      res.on('error', () => resolve('响应中断'));
      res.on('data', chunk => {
        raw += chunk;
        if (raw.length > 1048576) { resolve('响应过大'); res.destroy(); }
      });
      res.on('end', () => resolve(verdict(res.statusCode, raw)));
    });
    req.on('error', () => resolve('网络错误或超时'));
  });
}

export async function verify(db, request = query) {
  // The trigger uses a whitespace-insensitive TOML matcher. Recheck the raw
  // quoted address before making any authenticated diagnostic request.
  const rows = db.prepare("SELECT app_type AS app, CASE WHEN app_type='codex' " +
    "THEN json_extract(settings_config,'$.config') END AS toml, " + credentialSQL() +
    ' AS secret FROM providers p WHERE ' + siteSQL() + ' ORDER BY app_type,id').all();
  const results = new Map();
  const report = [];
  for (const { app, secret, toml } of rows) {
    let status = '没有可直接使用的供应商密钥';
    const trusted = app !== 'codex' || (typeof toml === 'string' && toml.split(/\r?\n/).filter(line =>
      /^\s*base_url\s*=\s*(["'])https:\/\/lacanien\.com(?::443)?(?:\/[a-z0-9._~/-]*)?\1\s*(?:#.*)?$/i.test(line)
    ).length === 1);
    if (!trusted) status = '无法确认原站地址';
    else if (typeof secret === 'string' && /^[\x21-\x7e]{8,1024}$/.test(secret) && !/[{}$]/.test(secret)) {
      if (!results.has(secret)) results.set(secret, await request(secret));
      status = results.get(secret);
    }
    report.push({ app, status });
  }
  return { report, unique: results.size };
}

if (process.argv[1] && pathToFileURL(process.argv[1]).href === import.meta.url) {
  if (process.argv.length !== 3 || process.argv[2] !== '--live') {
    console.log('仅 node verify.mjs --live 会联网。用 CC Switch 当前配置向 Lacanien 原站查询，不显示密钥或余额。');
  } else {
    try {
      const db = new DatabaseSync(join(homedir(), '.cc-switch', 'cc-switch.db'), { readOnly: true });
      try {
        db.exec('PRAGMA trusted_schema=OFF; PRAGMA busy_timeout=3000;');
        const { report, unique } = await verify(db);
        const totals = new Map();
        for (const item of report) {
          const key = item.app + ' · ' + item.status;
          totals.set(key, (totals.get(key) || 0) + 1);
        }
        for (const [label, count] of totals) console.log('%s × %d', label, count);
        console.log('共 %d 条配置，去重后查询 %d 次。', report.length, unique);
        if (report.some(r => r.status === 'HTTP 401' || r.status === 'HTTP 403'))
          console.log('原站拒绝授权。请到原站核对密钥状态，并在 CC Switch 内更新对应配置。请勿在聊天中发送密钥。');
        if (!report.length || report.some(r => r.status !== '已核实')) process.exitCode = 1;
      } finally {
        db.close();
      }
    } catch {
      console.error('验证未完成。请确认 CC Switch 数据库可读，且 Node.js 版本支持 node:sqlite。');
      process.exitCode = 1;
    }
  }
}
