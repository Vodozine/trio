@echo off
setlocal
cd /d "%~dp0"
rem Optional private overrides for this checkout, URL then model, one per line.
if exist ".vodo\codex-local.txt" (
    (
        set /p "TRIO_AI_URL="
        set /p "TRIO_MODEL="
    ) < ".vodo\codex-local.txt"
)
start "Trio Codex Live" "%~dp0desktop\target\debug\trio-desktop.exe" --codex-live %*
