@echo off
rem Führt die automatischen Tests aus (braucht das .NET 10 SDK und einmalig Internet für die Test-Pakete)
cd /d "%~dp0"
dotnet test tests\HomeAssistantControl.Tests\HomeAssistantControl.Tests.csproj
pause
