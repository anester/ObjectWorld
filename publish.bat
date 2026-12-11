@echo off
rem Publishes the last commit to artifacts\publish. Safe to run while autopilot is working.
rem Usage: publish.bat [-Run]
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\publish.ps1" %*
