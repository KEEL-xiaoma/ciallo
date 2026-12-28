@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "tool=%~dp0extras\cc-switch-usage"
where node.exe >nul 2>&1
if errorlevel 1 goto neednode
node.exe -e "require('node:sqlite')" >nul 2>&1
if errorlevel 1 goto neednode
echo.
echo    Ciallo   /   CC Switch · Lacanien 余额
echo.
echo    1   只读检查
echo    2   安装自动接入     修复已有配置，并处理今后新增或改址的账号
echo    3   只修现有配置     不添加自动规则
echo    4   联网验证         用已配置的密钥向原站查询一次
echo    5   停止自动接入     保留已安装的脚本
echo    6   撤销接入         停止规则并还原本工具管理的脚本
echo    0   退出
echo.
echo    自动接入会在本机 CC Switch 数据库中添加三个 SQLite 触发器。
echo    只处理 lacanien.com，保留自定义脚本和明确停用的查询。
echo    联网验证只访问 https://lacanien.com/v1/usage，不输出密钥或金额。
echo.
choice /c 1234560 /n /m "请选择 [1-6,0] "
if errorlevel 7 exit /b 0
if errorlevel 6 goto undo
if errorlevel 5 goto stop
if errorlevel 4 goto verify
if errorlevel 3 goto apply
if errorlevel 2 goto auto
if errorlevel 1 goto inspect
exit /b 0
:inspect
node.exe "%tool%\usage.mjs" check
goto done
:auto
node.exe "%tool%\usage.mjs" auto
goto done
:apply
node.exe "%tool%\usage.mjs" apply
goto done
:verify
node.exe "%tool%\verify.mjs" --live
goto done
:stop
node.exe "%tool%\usage.mjs" stop
goto done
:undo
node.exe "%tool%\usage.mjs" undo
goto done
:neednode
echo 需要支持 node:sqlite 的 Node.js 22.13+。也可以把 providers\lacanien.js 粘贴到额度脚本编辑器。
pause
exit /b 1
:done
set "rc=%errorlevel%"
echo.
pause
exit /b %rc%
