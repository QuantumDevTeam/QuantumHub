@echo off
rem waiter            - ask for a text
rem waiter some text  - show the window or change its text
rem waiter --hide     - close the window
setlocal DisableDelayedExpansion
set "text=%*"
if not defined text goto ask
set "text=%text:"=%"
if not defined text goto ask
if "%text%"=="--hide" goto hide
quantumhub call qh.waiter waiter.show "%text%"
exit /b
:ask
quantumhub call qh.waiter waiter.ask
exit /b
:hide
quantumhub call qh.waiter waiter.hide
