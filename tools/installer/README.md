> Legacy installer source retained for reference (0.9.15). Not validated for the 0.9.28 preview; use the complete portable ZIP.

# GlassKit Setup preview (Windows 11 x64)

**До проверки на чистой Windows это установочный preview, не готовый публичный релиз.** Inno Setup 7.1.1 получен из официального WinGet `JRSoftware.InnoSetup.7` (x64, current user); компилятор подписан Pyrsys B.V. Официальные [загрузки](https://jrsoftware.org/inno-setup/downloads) и [лицензия](https://jrsoftware.org/files/is/license.txt). Код GlassKit не включает и не перераспространяет IDE/компилятор. Setup использует стандартный Inno bootstrapper. Отдельный lifecycle helper на встроенном .NET Framework x64 не требует скачивания .NET SDK, runtime pack или администраторских прав на компьютере пользователя.

## Сборка

Выполнить из checkout, содержащего этот каталог, после завершения проверки публичного исходного экспорта, лицензий, атрибуции, иконок и переносимого ZIP. Компиляция требует явного `-ReviewedPreview`, имени проверенного публичного ZIP, полного SHA256 этого ZIP и точной минимальной версии VC runtime (фактический MSVC toolset, не ниже 14.51.36256.0):

```powershell
.\tools\installer\Build.ps1 -ReviewedPreview -PortableZip 'C:\path\GlassKit-0.9.15-preview-win-x64-public.zip' `
    -ExpectedSha256 '<утверждённый 64-символьный SHA256>' -VcMinimum '14.51.36256.0'
```

Указать `-Version` при другой версии Hub, `-Compiler` для нестандартного пути. Build проверяет подпись официального ISCC, точный SHA ZIP, безопасные пути и уникальность имён, побайтовые хэши каждого извлечённого файла, 8 модулей, версию Hub и обязательные notices/гайды. Генерирует новую immutable ownership marker, компилирует guard, запускает изолированные fixture tests, компилирует Setup в уникальный каталог `artifacts/installer-preview/Setup-...`. `InstallerReceipt.json` перечисляет SHA каждого файла, официальный compiler signer, SHA Setup, результат подписи. Без дополнительной подписи Setup unsigned; не отключать SmartScreen/антивирус ради запуска. Build **никогда не запускает Setup.exe**. Сборка нового preview не подменяет предыдущий ZIP/Setup.

## Установка и эксплуатация

- Windows 11 x64 22H2+; официальный [.NET Desktop Runtime 10 (x64)](https://dotnet.microsoft.com/download/dotnet/10.0). Для /MD preview требуется также [Microsoft Visual C++ Redistributable (x64)](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist) не старее версии MSVC фактической сборки. Проверка x64 registry и файлов VC DLL; Setup не скачивает и не ставит зависимости автоматически. Windows 11 содержит UCRT и .NET Framework для помощника.
- Per-user `PrivilegesRequired=lowest`, неизменяемая папка `%LOCALAPPDATA%\Programs\GlassKit\versions\<версия>`; нельзя устанавливать поверх portable или произвольного пути. Одна стабильная ссылка Start Menu на текущий Hub; Desktop необязателен и по умолчанию выключен при первой установке, выбор повторного запуска сохраняется Inno. Запуск Hub после установки выключен. Никакого автоматического запуска Dock/Audio, сервиса, Explorer-инъекций или регистрации сторонних расширений.
- При обновлении каждый ранее установленный bundled version хранится отдельно, installer ownership проверяется по восьми точным SHA имён EXE. Запущенные verified installer-owned процессы в этой сессии штатно останавливаются; unrelated portable/managed экземпляры не останавливаются. Hub может предпочесть существующий managed package из другого каталога; это не автоматическое обновление чужой установки. При ранее включённом Run для точной старой installer-owned команды она мигрирует на новую версию; новые Run entries не создаются. Старые версии сохраняются до штатного удаления; повтор той же версии с другим payload SHA отказывается (не смешивать сборки).
- Удаление через «Установленные приложения». Helper в начале подтверждает ownership, текущую сессию/PID/точный image path, live pipe server PID **до записи запроса**, token/protocol/id/PID в ответе. Dock/Audio получают официальный IPC stop; остальные только штатный CloseMainWindow, иначе отказ. Guard завершает своё восстановление сам; helper проверяет выход и исчезновение recovery state, read-only состояние/видимость Windows tray. Не завершаются задачи из других путей, нет terminate process, Explorer не меняется напрямую. Неотвечающий модуль/неоднозначный статус/изменённый EXE/недоступный guard блокируют запись или удаление. Некоторые предыдущие owned модули в этом случае могут уже быть остановлены, но файлы остаются.
- Удаляются только файлы, внесённые в штатный Inno uninstall log, и точные matching installer-owned `HKCU Run` values; никаких рекурсивных wildcard-delete, payload каталоги не следуют reparse points. `%LOCALAPPDATA%\GlassKit` (включая настройки, полки, управляемые пакеты) сохраняется. Чужие portable/managed версии, их автозапуск и пользовательские данные не удаляются.

## Обязательная отдельная чистая проверка до распространения

1. На disposable Windows 11 x64 без Desktop/VC runtime: prerequisites блокируют installation до файлов и дают официальные ссылки; отсутствие администраторских прав не должно вызывать запрос повышения прав для Setup.
2. С runtime: установка, страница Programs/ARP, стабильная ссылка Start, unchecked Desktop/launch, Hub старт вручную и находит все 8 bundled modules. Нет автозапуска по умолчанию.
3. Проверка двух **разных** версий, Dock active/guard, Audio, Windows taskbar original auto-hide; обновление с открытым Hub, корректный graceful stop, сохранение настроек и точное сохранение/миграция выбранных Run values; unrelated portable остаётся запущенным. Установка той же версии с другим SHA отказывается.
4. Неотвечающий owned IPC/guard, повреждённый marker/EXE, process path mismatch, denied access, reparse path: операция блокируется без force kill или удаления. Нормальное удаление освобождает Dock/guard, восстанавливает taskbar, сохраняет настройки/пользовательские файлы и удаляет исключительно logged install files/owned Run. Reboot проверяет отсутствие нежелательного автозапуска. Проверка изолированного ПК/VM, не на рабочем компьютере владельца.

Не обещать public readiness только по компиляции и fixture results. Физический repeat-click Dock, конкретные third-party app integrations и live Windows behavior имеют свои открытые gates.
