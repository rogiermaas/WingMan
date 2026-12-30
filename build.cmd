@echo off
setlocal
cd /d "%~dp0"
if /i not "%VSCMD_ARG_TGT_ARCH%"=="x64" (
  echo Open an x64 Native Tools Command Prompt for Visual Studio and run build.cmd.
  exit /b 1
)
if not exist build mkdir build
rc /nologo /fo build\WingMan.res WingMan.rc || exit /b 1
cl /nologo /c /W4 /WX /O1 /GS- /Zl /Fo:build\WingMan.obj WingMan.c || exit /b 1
link /nologo /subsystem:windows /entry:WingManEntry /nodefaultlib /dynamicbase /nxcompat /out:build\WingMan.exe build\WingMan.obj build\WingMan.res kernel32.lib user32.lib shell32.lib winhttp.lib || exit /b 1
