// A single predicate is shared between preview, installation and the optional
// SQLite triggers. The website link is intentionally never a credential source.
export const apps = ['codex', 'dsh', 'opencode', 'qoder', 'gemini', 'claude',
  'claude-desktop', 'openclaw', 'hermes', 'grokbuild', 'pi', 'omp', 'zcode', 'workbuddy'];
export const sqlText = s => "'" + s.replaceAll("'", "''") + "'";
const apiFields = ['baseURL', 'baseUrl', 'base_url', 'options.baseURL', 'options.baseUrl',
  'env.GOOGLE_GEMINI_BASE_URL', 'env.GEMINI_BASE_URL', 'env.ANTHROPIC_BASE_URL',
  'env.OPENAI_BASE_URL', 'env.OPENAI_API_BASE', 'env.GROK_BASE_URL'];

function goodAddress(address) {
  return "((lower(" + address + ") IN ('https://lacanien.com','https://lacanien.com:443')" +
    " OR lower(" + address + ") GLOB 'https://lacanien.com/*'" +
    " OR lower(" + address + ") GLOB 'https://lacanien.com:443/*')" +
    " AND " + address + " NOT GLOB '*[^A-Za-z0-9.:/_~-]*'" +
    " AND instr(substr(" + address + ",26),':')=0)";
}

// Accept one active model_providers.<name> section and one base_url. A
// commented-out URL, extra base URL or multiline string is not sufficient.
function codexAddress(config) {
  return [
    'EXISTS (WITH raw(t) AS (SELECT char(10) || replace(replace(replace(replace(',
    "  json_extract(" + config + ",'$.config'),char(13),''),char(9),''),' ',''),char(39),char(34)) || char(10)),",
    'parts AS (SELECT t, instr(t,char(10)||\'model_provider="\') AS mp,',
    "  instr(t,char(10)||'base_url=\"') AS bp FROM raw WHERE instr(t,'\"\"\"')=0),",
    'pieces AS (SELECT t, mp, bp, substr(t,mp+17) AS p, substr(t,bp+11) AS b',
    "  FROM parts WHERE mp>0 AND bp>mp AND instr(substr(t,bp+11),char(10)||'base_url=')=0",
    "  AND instr(substr(t,mp+17),char(10)||'model_provider=')=0),",
    'fields AS (SELECT t,mp,bp,substr(p,1,instr(p,char(34))-1) AS provider,',
    '  substr(b,1,instr(b,char(34))-1) AS addr FROM pieces),',
    "active AS (SELECT *, instr(t,char(10)||'[model_providers.'||provider||']'||char(10)) AS pos",
    "  FROM fields WHERE length(provider)>0 AND provider NOT GLOB '*[^A-Za-z0-9_-]*')",
    'SELECT 1 FROM active WHERE pos>mp AND pos<bp',
    "  AND instr(substr(t,pos+2,bp-pos-2),char(10)||'[')=0 AND " + goodAddress('addr') + ')'
  ].join('\n');
}

export function siteSQL(alias = 'p') {
  const cfg = alias + '.settings_config', app = alias + '.app_type';
  const sources = apiFields.map(k => "SELECT json_extract(" + cfg + ",'$." + k + "') AS addr").join(' UNION ALL ');
  return [
    '(CASE WHEN ' + app + ' NOT IN (' + apps.map(sqlText).join(',') + ')',
    " OR coalesce(" + alias + ".category,'') IN ('official','local')",
    ' OR NOT json_valid(' + cfg + ') OR NOT json_valid(' + alias + '.meta) THEN 0',
    " WHEN json_type(" + alias + ".meta)!='object' THEN 0",
    " WHEN " + app + "='codex' THEN " + codexAddress(cfg),
    ' ELSE (SELECT coalesce(min(CASE WHEN ' + goodAddress('addr') + ' THEN 1 ELSE 0 END),0)',
    '  FROM (' + sources + ") WHERE addr IS NOT NULL AND addr!='') END)"
  ].join('\n');
}

// Deliberately limited to the credential locations of the supported apps.
// An environment reference is never expanded and credentials never enter SQL.
export function credentialSQL() {
  const field = key => "nullif(json_extract(settings_config,'$." + key + "'),'')";
  return [
    'CASE app_type',
    "WHEN 'codex' THEN " + field('auth.OPENAI_API_KEY'),
    "WHEN 'gemini' THEN " + field('env.GEMINI_API_KEY'),
    "WHEN 'claude' THEN coalesce(" + field('env.ANTHROPIC_AUTH_TOKEN') + ',' + field('env.ANTHROPIC_API_KEY') + ')',
    "WHEN 'claude-desktop' THEN coalesce(" + field('env.ANTHROPIC_AUTH_TOKEN') + ',' + field('env.ANTHROPIC_API_KEY') + ')',
    "WHEN 'qoder' THEN " + field('apiKey'),
    'ELSE coalesce(' + [field('options.apiKey'), field('apiKey'), field('env.OPENAI_API_KEY')].join(',') + ') END'
  ].join(' ');
}
