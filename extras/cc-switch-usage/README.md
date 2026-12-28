# CC Switch · Lacanien 余额

让 CC Switch 使用每条供应商配置自带的密钥，向 `https://lacanien.com/v1/usage` 查询余额。地址已带 `/v1` 或末尾斜杠时也只请求一次正确路径。余额为零时显示 0，接口异常时不伪造数字。

这是 [Ciallo](../../README.md) 仓库里的独立配套工具。它不读取 Codex 会话，不修改 Ciallo，不改模型、供应商顺序、当前选中项或密钥。

## 安装

Windows 用户在仓库根目录双击 [CC-Switch.cmd](../../CC-Switch.cmd)，需要带 `node:sqlite` 的 Node.js 22.13 或更新版本，推荐 Node.js 24 LTS 或更新版。无需 npm 安装。安装完成后，余额查询和自动接入都不依赖 Node.js 进程。

| 选项 | 用途 | 对本机的影响 |
| --- | --- | --- |
| 1 | 只读检查 | 显示符合条件的条目、处理计划与规则状态 |
| 2 | 自动接入 | 备份后处理已有条目，添加新增、编辑和改址三条 SQLite 触发器 |
| 3 | 一次性修复 | 只处理现有条目，不新增规则。已开启的规则保持原样 |
| 4 | 联网验证 | 对匹配条目的供应商密钥去重，每把只向原站发一次 GET。只打印各应用的结果和数量 |
| 5 | 停止接入 | 移除本工具的三条匹配规则，保留已配置的脚本 |
| 6 | 撤销接入 | 停止规则，并按标记还原当前站点中仍由本工具管理的脚本 |

打开 CC Switch 刷新供应商列表。如果旧窗口还显示之前的结果，重新打开窗口或重启 CC Switch。安装时不要同时在编辑框内保存配置，避免旧窗口覆盖刚更新的内容。

### 只用单条脚本

没有 Node.js 时，可以在 CC Switch 的额度查询编辑器中粘贴 [providers/lacanien.js](providers/lacanien.js) 全文。保留 `{{baseUrl}}` 和 `{{apiKey}}` 占位符，使用原有凭据。这个方法只作用于当前配置。

## 适配和保护范围

- 在 CC Switch 4.0.61 的本机数据库结构上验证。支持 Codex、DeepSeek Harness、Gemini CLI、OpenCode 和 Qoder CLI 常见配置结构。另有若干应用的兼容字段，匹配以 [site.mjs](site.mjs) 为准。依赖 CC Switch 本身能解析供应商凭据并支持额度脚本。
- 只认 `https://lacanien.com`，接受默认端口 443 及常见 API 路径。匹配看配置中的 API 地址，不看供应商名称、备注或官网链接。不接受相似域名、明文 HTTP、嵌入凭据的 URL 或其他端口。Codex 的多端点、复杂 TOML 与地址冲突配置会保守跳过。
- 新增查询默认每 30 分钟由 CC Switch 刷新，超时 10 秒。已有通用模板保留原来的刷新间隔和超时。已有手写代码、单独的凭据覆盖、手动停用的脚本和官方登录由用户自行管理。
- 只替换两种已知的 `/user/balance` 通用模板，不执行数据库里的任意 JavaScript。当前版本的查询脚本再次检查实际地址。接口返回的 `remaining` 优先，其次是 `quota.remaining` 和 `balance`。
- 从 Lacanien 改址到其他站点时，未改动的自动新增脚本会撤下。原来是通用模板的条目会恢复通用模板并暂停查询，避免把请求发往新站点。改成其他自定义脚本后本工具不会覆盖它。
- 自动接入使用 SQLite 内置 JSON 函数，直接扩展本地数据库，属于社区适配。不会安装常驻进程或修改 CC Switch 程序文件。换机器、导入旧库、重建表或大版本升级后再选 1 核对。若新版变更了数据库结构，建议升级前先选 5，确认兼容后再选 2。

## 命令行与回滚

在本目录执行。默认数据库为 `~/.cc-switch/cc-switch.db`，可给 `usage.mjs` 添加 `--db 路径`。联网验证只读默认数据库，遇到重定向不会继续转发凭据。

```powershell
node usage.mjs check
node usage.mjs apply --app codex
node usage.mjs auto
node verify.mjs --live
node usage.mjs stop
node usage.mjs undo
```

已有配置在同一事务内更新。改动前会将条目 ID、应用类型、原模板状态和已知通用脚本保存至数据库旁的 `cc-switch-usage-backups`，不包含 API Key、完整配置或查询结果。备份失败会中止写入。以后新增的条目通过脚本末尾的注释记录原模板类型，无需为每条新账号写文件。备份仍含本机条目标识，请勿公开上传。

若只想恢复安装时的一批配置，使用 `node usage.mjs restore "备份文件的完整路径"`，它会先停用自动规则。遇到已改脚本、条目缺失或冲突的同名规则会整批中止，保留当前数据。选项 6 对当前仍带工具标记的条目做批量还原，不清理备份文件。

## 常见问题

| 情况 | 处理方式 |
| --- | --- |
| HTTP 404 | 核对实际 API 地址和脚本路径。选项 1 显示“保留已有脚本”时，检查是否有旧手写脚本 |
| HTTP 401 / 403 | 原站拒绝凭据或缺少权限。在原站核对密钥状态，然后在 CC Switch 更新该条配置。不需要把密钥发给任何人 |
| HTTP 429 | 等待服务端限流解除，适当延长刷新间隔 |
| 查不到金额 | 查看原站是否提供可用余额。工具不会用模型消耗推算余额 |
| 已开启规则但新条目没显示 | 检查站点、应用、手动停用状态及自定义脚本，重新载入供应商列表 |

[CC Switch 额度脚本执行器](https://github.com/farion1231/cc-switch/blob/v4.0.61/src-tauri/src/usage_script.rs) · [供应商凭据解析](https://github.com/farion1231/cc-switch/blob/v4.0.61/src-tauri/src/services/provider/usage.rs) · [MIT](LICENSE)
