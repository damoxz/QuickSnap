@echo off
rem Build QuickSnap single-file EXE using the .NET Framework compiler (built into Windows).
rem No SDK / NuGet / internet required. Produces QuickSnap.exe with no external runtime dependency.
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe

if not exist obj mkdir obj

if not exist app.ico (
  "%CSC%" /nologo /target:exe /out:obj\genicon.exe genicon.cs
  if errorlevel 1 goto fail
  obj\genicon.exe app.ico
  if errorlevel 1 goto fail
  del /q obj\genicon.exe
)

"%CSC%" /nologo /target:winexe /optimize+ /out:QuickSnap.exe /win32manifest:app.manifest /win32icon:app.ico /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll src\*.cs
if errorlevel 1 goto fail
echo Build OK: QuickSnap.exe

rem ---- Authenticode signing (optional) ----
rem A signed executable is the only reliable way to stop SmartScreen / antivirus
rem warnings on unsigned, low-reputation files. Provide a code-signing certificate
rem (trusted one is best; a self-signed one works only where the certificate is trusted).
if exist "QuickSnap.pfx" goto signpfx
if defined QS_CERT_THUMBPRINT goto signthumb
echo NOTE: QuickSnap.exe is NOT signed. Run "sign.ps1 -NewSelfSigned" or put a
echo       trusted code-signing certificate as QuickSnap.pfx next to this file
echo       to sign the build automatically.
goto end

:signpfx
powershell -NoProfile -ExecutionPolicy Bypass -File "sign.ps1" -ExePath "QuickSnap.exe" -Pfx "QuickSnap.pfx"
if errorlevel 1 echo WARNING: signing failed, QuickSnap.exe was left unsigned.
goto end

:signthumb
powershell -NoProfile -ExecutionPolicy Bypass -File "sign.ps1" -ExePath "QuickSnap.exe" -Thumbprint "%QS_CERT_THUMBPRINT%"
if errorlevel 1 echo WARNING: signing failed, QuickSnap.exe was left unsigned.
goto end

:fail
echo Build FAILED.

:end
