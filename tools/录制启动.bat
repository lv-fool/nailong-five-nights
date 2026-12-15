@echo off
rem One-click launch for recording the silent promo (see docs/10 section 6.0).
rem Starts the game straight into promo mode: 5.8s countdown, then ~96s of takes.
rem NOTE: call the exe directly (not via start) so SmartScreen does not block background launches.
cd /d "%~dp0..\Builds\Windows"
NailongFiveNights.exe -screen-width 1920 -screen-height 1080 -screen-fullscreen 1 -promo
