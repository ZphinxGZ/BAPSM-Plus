
@echo off
title BAPSM+ Azure Deployment
cd /d "%~dp0"

echo [1/5] Pulling latest code...
git pull --ff-only origin main
if errorlevel 1 goto error

echo [2/5] Cleaning old publish...
if exist publish rmdir /s /q publish
if exist deploy.zip del deploy.zip

echo [3/5] Building application...
dotnet publish BAPStockManagement/BAPStockManagement.csproj -c Release -o ./publish
if errorlevel 1 goto error

echo [4/5] Creating ZIP...
powershell -NoProfile -Command "Compress-Archive -Path './publish/*' -DestinationPath './deploy.zip' -Force -ErrorAction Stop"
if errorlevel 1 goto error

echo [5/5] Deploying to Azure...
call az webapp deploy --resource-group BAPSM-RG --name bapsm-plus --src-path deploy.zip --type zip
if errorlevel 1 goto error

echo.
echo DEPLOYMENT SUCCESSFUL!
pause
exit /b 0

:error
echo.
echo DEPLOYMENT FAILED!
pause
exit /b 1
