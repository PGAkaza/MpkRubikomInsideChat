# Проверки CorpChatApp

Запускайте в Developer PowerShell для Visual Studio из корня проекта. Нужны .NET Framework 4.7.2 Developer Pack и загруженный профиль Windows для DPAPI. При первой сборке восстановите зависимости приложения командой `MSBuild.exe CorpChatApp.csproj /t:Restore`.

```powershell
MSBuild.exe Tests\CorpChatApp.Tests.csproj /t:Rebuild /p:Configuration=Release /warnaserror
.\Tests\bin\Release\CorpChatApp.Tests.exe

MSBuild.exe Tests\CorpChatApp.Tests.csproj /t:Rebuild /p:Configuration=Debug /p:Prefer32Bit=false /warnaserror
.\Tests\bin\Debug\CorpChatApp.Tests.exe
```

Код возврата 0 означает, что все сценарии пройдены. В конце выводится разрядность процесса. На 64-разрядной Windows второй запуск проверяет библиотеку SQLite x64.

Тесты создают отдельные базы во временном каталоге и удаляют их при завершении. TCP и UDP используют только 127.0.0.1 и автоматически назначенные порты. Настройки сохраняются в профиле тестового исполняемого файла. Тесты WPF записывают PNG обеих тем рядом с тестовым исполняемым файлом.

Для проверки в реальной сети нужны два компьютера. Отдельно проверьте сворачивание и возврат через значок в трее, системный буфер обмена, перетаскивание файлов и автозапуск после входа в Windows.
