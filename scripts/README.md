# scripts

## publish.ps1

Собирает портативную установку в `artifacts/QuantumHub`: хаб, GUI, CLI, плагины, пример и `.qhp`-архивы, вместе с
лицензией и уведомлениями. Папку можно положить куда угодно.

```bash
powershell -ExecutionPolicy Bypass -File scripts/publish.ps1
```

`-NoGui` пропускает GUI, `-Output` меняет папку, `-Configuration` меняет конфигурацию.

## docs.ps1

Генерирует сайт документации в `artifacts/docs` из комментариев в коде и статей в `docs`. Используется DocFX,
он ставится локально для репозитория через `dotnet tool restore`.

```bash
powershell -ExecutionPolicy Bypass -File scripts/docs.ps1 -Serve
```

С `-Serve` сайт откроется на `http://localhost:8080`. Открыть `index.html` просто как файл не получится: поиск и
навигации нужен веб-сервер.

## release.ps1

Прогоняет тесты, вызывает `publish.ps1` и собирает релиз в `artifacts/release`: установщик, `.qhp`, пакеты SDK и
контрольные суммы. Папка вывода при этом стирается. `-SkipTests` пропускает тесты, `-Output` меняет папку.
`-Android` добавляет подписанный APK, `-Docs <папка>` — архив с документацией для Obsidian.

## markdown.ps1

Собирает плагин Markdown Viewer в `artifacts/markdown/qh.markdown.qhp`. В `publish.ps1` он не входит: со своей копией WinUI пакет весит
больше 30 МБ.

## android-setup.ps1, android-key.ps1 и android-build.ps1

Первый ставит всё для сборки приложения Android в одну папку, второй собирает APK в `artifacts/mobile` и с `-Install`
ставит его на телефон. `android-key.ps1` один раз создаёт ключ для релизного APK: копию храни отдельно, в репозиторий не клади. Подробнее в [mobile/README.md](../mobile/README.md).
