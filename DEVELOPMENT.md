# Разработка Assistent

## Требования

- Windows с поддержкой WPF.
- .NET 10 SDK для текущей версии проекта.
- Windows Desktop Runtime 10 для запуска собранного приложения.

## Сборка и запуск

Из корня проекта:

```powershell
dotnet restore
dotnet build Assistent.csproj
dotnet run --project Assistent.csproj
```

Чтобы выполнить контрольную сборку отдельно от запущенного приложения, можно указать отдельный каталог:

```powershell
dotnet build Assistent.csproj --no-restore -p:OutputPath=bin\HandoffCheck\
```

## Данные и резервные копии

Рабочая база SQLite хранится в `%LOCALAPPDATA%\Assistent\assistent.db`.
JSON-экспорт можно создать из настроек приложения. Резервные копии проекта следует хранить в каталоге `backups/`; он исключён из Git вместе с файлами SQLite.

Перед миграцией базы сделайте резервную копию. Не добавляйте в Git рабочую базу, её журналы SQLite или JSON-файлы с пользовательскими данными.
