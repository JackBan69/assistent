# Разработка Assistent

## Требования

- Windows с поддержкой WPF.
- .NET 10 SDK для текущей версии проекта.
- Windows Desktop Runtime 10 для запуска собранного приложения.

## Сборка и запуск

Исходники и файл проекта находятся в `src/`. Из корня репозитория:

```powershell
dotnet restore src\Assistent.csproj
dotnet build src\Assistent.csproj
dotnet run --project src\Assistent.csproj
```

Чтобы выполнить контрольную сборку отдельно от запущенного приложения, задайте отдельный каталог вывода относительно проекта:

```powershell
dotnet build src\Assistent.csproj --no-restore -p:OutputPath=bin\HandoffCheck\
```

Корневой `NuGet.Config` оставляет источники пакетов без изменений и задаёт `https://data.nuget.org/v3/index.json` отдельным источником данных аудита уязвимостей.

## Данные и резервные копии

Рабочая база SQLite хранится в `%LOCALAPPDATA%\Assistent\assistent.db`.
JSON-экспорт можно создать из настроек приложения. Резервные копии проекта следует хранить в каталоге `backups/`; он исключён из Git вместе с файлами SQLite.

Перед миграцией базы сделайте резервную копию. Не добавляйте в Git рабочую базу, её журналы SQLite или JSON-файлы с пользовательскими данными.
