@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "tool=%~dp0extras\cc-switch-usage"
set "runtime=%~dp0runtime\node.exe"
set "NODE_OPTIONS="
set "NODE_PATH="
set "NODE_TLS_REJECT_UNAUTHORIZED="
set "rc=1"
echo.
echo   Ciallo  1.1.2    /    CC Switch  ·  Lacanien 余额
echo   ------------------------------------------------------
if not exist "%tool%\usage.mjs" goto incomplete
if exist "%runtime%" goto bundled
if exist "%~dp0runtime\LICENSE" goto incomplete
for %%P in (node.exe) do set "runtime=%%~$PATH:P"
if not defined runtime goto neednode
goto ready
:bundled
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop';try { $s=[IO.File]::OpenRead($env:runtime); $h=[Security.Cryptography.SHA256]::Create(); $hash=[BitConverter]::ToString($h.ComputeHash($s)).Replace('-',''); if($hash -ne '14319838b3f355e0398c13569a90270bce4fc68f25189f58c59b03dadae0e6d5'){exit 1} } catch { exit 1 } finally { if($s){$s.Dispose()}; if($h){$h.Dispose()} }"
if errorlevel 1 goto corrupt
:ready
"%runtime%" --no-warnings -e "require('node:sqlite')" >nul 2>&1
if errorlevel 1 goto neednode
echo   当前只读检查，不联网，不改配置。以下汇总不显示账号名称。
echo.
"%runtime%" --no-warnings "%tool%\usage.mjs" check --summary
if errorlevel 1 goto done
echo.
echo   1   查看明细         仅本机查看，含供应商名称
echo   2   开启自动接入     备份并处理现有配置，以后新增也自动接入
echo   3   只修现有配置     备份后处理一次，保留当前自动接入状态
echo   4   联网验证         仅向原站查余额，不显示密钥或金额
echo   5   停止自动接入     保留已配置的脚本
echo   6   撤销接入         停止规则并还原可确认的受管脚本
echo   0   退出
echo.
echo   已有手写脚本或已停用的查询会保留。无需输入密钥。
echo   已接入的用户可直接在 CC Switch 供应商卡片上点击金额刷新。
echo.
"%SystemRoot%\System32\choice.exe" /c 1234560 /n /m "请选择 [1-6,0] "
if errorlevel 7 exit /b 0
if errorlevel 6 goto undo
if errorlevel 5 goto stop
if errorlevel 4 goto verify
if errorlevel 3 goto apply
if errorlevel 2 goto auto
if errorlevel 1 goto inspect
exit /b 0
:inspect
"%runtime%" --no-warnings "%tool%\usage.mjs" check
set "rc=%errorlevel%"
goto done
:auto
echo 将在本机 CC Switch 数据库中加入三条规则，并为匹配配置补全余额查询。
echo CC Switch 刷新时会使用已保存的密钥向 https://lacanien.com/v1/usage 查询。
set "action=auto"
goto confirm
:apply
echo 将为现有匹配配置补全余额查询。CC Switch 刷新时会用已有密钥向原站查询。
set "action=apply"
goto confirm
:verify
echo 将使用匹配配置的密钥向 https://lacanien.com/v1/usage 各查一次，不发送对话。
set "action=verify"
goto confirm
:stop
echo 将停用本工具安装的自动接入规则。现有余额查询脚本继续生效。
set "action=stop"
goto confirm
:undo
echo 将停用自动接入规则，并还原可核对的受管脚本。保留备份和用户另行修改的脚本。
set "action=undo"
:confirm
"%SystemRoot%\System32\choice.exe" /c NY /d N /t 60 /n /m "继续吗？按 Y 确认，按 N 取消。60 秒后自动取消 [N/Y] "
if not "%errorlevel%"=="2" exit /b 0
if "%action%"=="verify" goto live
"%runtime%" --no-warnings "%tool%\usage.mjs" "%action%" --summary
set "rc=%errorlevel%"
if not "%rc%"=="0" goto done
echo 重新打开 CC Switch 的供应商列表，点击对应卡片的余额可刷新。
goto done
:live
"%runtime%" --no-warnings "%tool%\verify.mjs" --live
set "rc=%errorlevel%"
goto done
:corrupt
echo 随包运行时未通过 SHA-256 校验，已停止。请核对下载来源和文件完整性。
goto done
:incomplete
echo 文件不完整。请先把 ZIP 全部解压到同一目录，再双击 CC-Switch.cmd。
goto done
:neednode
echo 源码版批量工具需要带 node:sqlite 的 Node.js 22.13 或更高版本。
echo 也可以按 00-先读我.txt 的单卡步骤，在 CC Switch 内手动粘贴脚本。
:done
echo.
if /i not "%~1"=="--quiet" pause
exit /b %rc%
