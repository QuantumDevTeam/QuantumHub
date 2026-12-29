# Что за проекты

В решении 49 проектов. Выглядит много, но идея простая: **каждый процесс получает только то, что
ему нужно**. Хабу незачем знать про WinUI, GUI незачем уметь загружать плагины, а внешнему плагину
незачем тянуть всё ядро.

## Что работает во время выполнения

Сначала посмотрим на живую систему. Это три вида процессов:

```mermaid
flowchart LR
    subgraph ext["Внешний процесс (Rider, консоль, Python)"]
        C["Твой код"] --> HC["HubClient"]
    end
    subgraph hub["QuantumHub.Service.exe"]
        S["Session"] --> R["Router"]
        R --> LP["LoadedPlugin"]
        LP --> P["Код DLL-плагина"]
        R --> API["HubApi"]
    end
    subgraph gui["QuantumHub.Gui.exe"]
        W["Окно и страницы"] --> HC2["HubClient"]
        W --> N["Нативная UI-DLL плагина"]
    end
    HC <-- "shm или pipe" --> S
    HC2 <-- "shm" --> S
```

Запомни главное: **GUI и внешний плагин для хаба одно и то же**, это клиенты с `HubClient`. Хаб
не отличает админку от плагина для Rider ничем, кроме поля `role`.

## Кто на кого ссылается

Стрелка значит «ссылается на». Заметь, что всё сходится к `Contracts`, а зависимостей по кругу нет.

```mermaid
flowchart TD
    Contracts["QuantumHub.Contracts<br/>типы и интерфейсы"]
    Proto["QuantumHub.ProtoMemProtocol<br/>транспорты"]
    Client["QuantumHub.Client<br/>SDK клиента"]
    Core["QuantumHub.Core<br/>ядро"]
    Service["QuantumHub.Service<br/>exe хаба"]
    UiC["QuantumHub.Ui.Contracts<br/>контракт нативного UI"]
    Gui["QuantumHub.Gui<br/>exe админки"]
    Plugins["Плагины"]
    PluginUi["UI-часть плагина"]
    Ext["Внешний плагин и внешние части"]

    Proto --> Contracts
    Client --> Proto
    Core --> Proto
    Service --> Core
    UiC --> Contracts
    Gui --> Client
    Gui --> UiC
    Plugins --> Contracts
    PluginUi --> UiC
    Ext --> Client
```

Что отсюда следует:

- **Плагин ссылается только на `Contracts`.** Он не видит ядро и не может полезть в его внутренности.
  Поэтому ядро можно переписать, не сломав ни одного плагина.
- **`Core` не ссылается на `Client`, и наоборот.** Они встречаются только в протоколе.
- **`Service` — это почти пустой exe**, вся логика в `Core`. Поэтому тесты могут запустить настоящий хаб
  прямо у себя в процессе.
- **Только `Gui` и `Ui.Contracts` знают про WinUI.** Хаб остаётся лёгким.

## Проекты по порядку

### Основа

| Проект | Что это | Подробнее |
|---|---|---|
| `contracts/proto` | Описание всего, что идёт по проводу. Это не C#-проект, а исходники protobuf | [README](../contracts/README.md) |
| `QuantumHub.Contracts` | Классы из proto плюс интерфейсы плагина. Самая важная сборка: это публичный API | [README](../src/QuantumHub.Contracts/README.md) |
| `QuantumHub.ProtoMemProtocol` | Транспорты: кольца в памяти, pipe, кадры. Общий код хаба и клиента | [README](../src/QuantumHub.ProtoMemProtocol/README.md) |

### Хаб

| Проект | Что это | Подробнее |
|---|---|---|
| `QuantumHub.Core` | Всё ядро: роутер, загрузка плагинов, зависимости, конфиги, рукопожатие | [README](../src/QuantumHub.Core/README.md) |
| `QuantumHub.Service` | Exe: разбирает аргументы, следит за единственностью и запускает `Core` | [README](../src/QuantumHub.Service/README.md) |

### Клиенты

| Проект | Что это | Подробнее |
|---|---|---|
| `QuantumHub.Client` | SDK для внешних плагинов на .NET. Им же пользуется GUI | [README](../src/QuantumHub.Client/README.md) |
| `QuantumHub.Gui` | Админка на WinUI 3: окно, трей, страницы плагинов | [README](../src/QuantumHub.Gui/README.md) |
| `QuantumHub.Cli` | Командная строка `quantumhub` | [README](../src/QuantumHub.Cli/README.md) |
| `QuantumHub.Ui.Contracts` | Интерфейс нативной страницы. Отдельно, потому что зависит от WinUI | [README](../src/QuantumHub.Ui.Contracts/README.md) |
| `QuantumHub.Setup` | Установщик и деинсталлятор в одном exe | [README](../src/QuantumHub.Setup/README.md) |

### Плагины

Каждый плагин — отдельная часть. Напрямую друг на друга они не ссылаются, а общаются через хаб: один объявляет возможность,
другой вызывает её по имени. Поэтому любой можно заменить или убрать. Плагин может что-то делать, предоставлять API и
иметь настройки, но ничего из этого не обязан. Логика отделена от железа интерфейсами и проверяется тестами.

| Плагин | Что делает | Предоставляет | Нужно ему |
|---|---|---|---|
| [User Activity](../plugins/QuantumHub.Plugin.Activity/README.md) | Окно в фокусе, процессы, простой, запущен ли VR | `user.activity` | |
| [Presence](../plugins/QuantumHub.Plugin.Presence/README.md) | DND, Deep Flow и свои статусы, строка над панелью задач | `user.presence` | `user.activity`, `audio.devices`*, `obs.studio`* |
| [System Specs](../plugins/QuantumHub.Plugin.SystemSpecs/README.md) | Характеристики и загрузка компьютера | `system.specs`, `system.stats` | |
| [Audio Devices](../plugins/QuantumHub.Plugin.AudioDevices/README.md) | Устройства, приложения со звуком, громкость, уровни микрофонов, воспроизведение | `audio.devices` | |
| [Sound](../plugins/QuantumHub.Plugin.Sound/README.md) | Проигрывает звуки по просьбе других плагинов: несколько сразу, из файла или памяти | `audio.sound` | `audio.devices` |
| [Icons](../plugins/QuantumHub.Plugin.Icons/README.md) | Хранилище иконок: общий набор, иконки плагинов и картинки пользователя | `ui.icons` | |
| [File Types](../plugins/QuantumHub.Plugin.FileTypes/README.md) | Файлы и ссылки плагинов в Windows | | `ui.icons`* |
| [Markdown Viewer](../plugins/QuantumHub.Plugin.Markdown/README.md) | Просмотр файлов `.md` в своём окне. Ставится отдельно | | `qh.files`* |
| [Mic Switcher](../plugins/QuantumHub.Plugin.MicSwitcher/README.md) | Переключает на микрофон, где появился голос | `audio.micswitch` | `audio.devices`, `ui.notifications`*, `vr.session`* |
| [Notifications](../plugins/QuantumHub.Plugin.Notifications/README.md) | Всплывающие окошки с кнопками для всех | `ui.notifications` | `obs.studio`* |
| [OBS](../plugins/QuantumHub.Plugin.Obs/README.md) | Виджеты для OBS и сигнал, что он запущен | `obs.studio` | `user.activity`, `media.player`*, `ui.notifications`* |
| [Music](../plugins/QuantumHub.Plugin.Music/README.md) | Трек, уведомления, приглушение | `media.player` | `audio.devices`*, `ui.notifications`* |
| [VR Switcher](../plugins/QuantumHub.Plugin.VrSwitcher/README.md) | Переводит звук на гарнитуру, пресеты | `vr.session` | `audio.devices`, `user.activity` |
| [Pico Sleep Mode](../plugins/QuantumHub.Plugin.PicoAntiSleep/README.md) | Не даёт шлему заснуть | `vr.pico.sleep` | `vr.session` |
| [Discord](../plugins/QuantumHub.Plugin.Discord/README.md) | Ядро Discord: сессии IPC и конвейер Rich Presence для аппов, своих функций нет | `discord.ipc`, `discord.presence` | |
| [Discord Remote](../plugins/QuantumHub.Plugin.DiscordRemote/README.md) | Пульт: пользователь, мьют, звук, канал с участниками, пинг, демка | `discord.remote` | `discord.ipc` |
| [Discord Status](../plugins/QuantumHub.Plugin.DiscordStatus/README.md) | Свой Rich Presence из настроек, апп для конвейера | | `discord.presence` |
| [SteamVR Dashboard](../plugins/QuantumHub.Plugin.VrDashboard/README.md) | Вкладка в меню SteamVR: звук, Discord, режим сна, чатбокс | | `user.activity`, `vr.session`*, `discord.remote`*, `vr.pico.sleep`*, `vrchat.chatbox`* |
| [VRChat OSC](../plugins/QuantumHub.Plugin.VrChatOsc/README.md) | Связь с игрой: чат, аватар, трекеры, приём | `vrchat.osc` | |
| [VRChat Chatbox](../plugins/QuantumHub.Plugin.Chatbox/README.md) | Строки в чатбоксе, статус, мини-окно | `vrchat.chatbox` | `vrchat.osc`, `user.activity`, `media.player`*, `system.stats`*, `obs.studio`* |
| [Mobile](../plugins/QuantumHub.Plugin.Mobile/README.md) | Связь с телефоном на Android: сопряжение, вызовы, события, потоки | `mobile.link` | `ui.notifications`* |
| [Mobile Screen](../plugins/QuantumHub.Plugin.MobileScreen/README.md) | Экран телефона в окне | `mobile.screen` | `mobile.link` |
| [Mobile Camera](../plugins/QuantumHub.Plugin.MobileCamera/README.md) | Камера телефона в окне и для других плагинов | `mobile.camera` | `mobile.link` |
| [Mobile Discord](../plugins/QuantumHub.Plugin.MobileDiscord/README.md) | Пульт Discord в приложении на телефоне | | `mobile.link`, `discord.remote` |
| [Mobile Music](../plugins/QuantumHub.Plugin.MobileMusic/README.md) | Музыка с ПК: плеер в шторке и пульт | | `mobile.link`, `media.player` |
| [Mobile Audio](../plugins/QuantumHub.Plugin.MobileAudio/README.md) | Пульт громкости и устройств звука | | `mobile.link`, `audio.devices` |
| [Mobile Chatbox](../plugins/QuantumHub.Plugin.MobileChatbox/README.md) | Пульт чатбокса VRChat | | `mobile.link`, `vrchat.chatbox` |
| [Mobile Presence](../plugins/QuantumHub.Plugin.MobilePresence/README.md) | Пульт статусов | | `mobile.link`, `user.presence` |
| [Mobile VR](../plugins/QuantumHub.Plugin.MobileVr/README.md) | Пульт VR: звук и сон Pico | | `mobile.link`, `vr.session` |
| [Mobile Notifications](../plugins/QuantumHub.Plugin.MobileNotify/README.md) | Повторяет уведомления ПК на телефоне | | `mobile.link`, `ui.notifications` |
| [UUID Backend](../plugins/QuantumHub.Plugin.UuidBackend/README.md) | Пример: хабовая половина разделённого плагина | | |

Звёздочкой отмечены необязательные зависимости: без них плагин работает, просто умеет меньше.

```mermaid
flowchart BT
    Chatbox["VRChat Chatbox"] --> Osc["VRChat OSC"]
    Chatbox --> Activity["User Activity"]
    Chatbox -.-> Music
    Chatbox -.-> Specs["System Specs"]
    Switcher["VR Switcher"] --> Audio["Audio Devices"]
    Switcher --> Activity
    Pico["Pico Sleep Mode"] --> Switcher
    Presence --> Activity
    Presence -.-> Audio
    Music -.-> Audio
    Music -.-> Notify["Notifications"]
    Mic["Mic Switcher"] --> Audio
    Mic -.-> Notify
    Mic -.-> Switcher
    Obs["OBS"] --> Activity
    Obs -.-> Music
    Notify -.-> Obs
    Presence -.-> Obs
    Chatbox -.-> Obs
```

Сплошная стрелка — обязательная зависимость, пунктирная — необязательная.

Нативная страница [User Activity UI](../plugins/QuantumHub.Plugin.Activity.Ui/README.md) показывает, как плагин рисует свой интерфейс на WinUI.
Так же сделан редактор статусов [Presence UI](../plugins/QuantumHub.Plugin.Presence.Ui/README.md).

### Внешние части плагинов

Хаб — фоновый процесс без окон. Всё, что плагин хочет показать на экране, живёт в отдельном маленьком приложении, которое плагин
запускает сам. Оно подключается к хабу обычным клиентом и закрывается, если хаб пропал.

| Проект | Чья часть | Что это |
|---|---|---|
| [QuantumHub.Notifier](../companions/QuantumHub.Notifier/README.md) | Notifications | Всплывающие окошки |
| [QuantumHub.Opener](../companions/QuantumHub.Opener/README.md) | File Types | Отдаёт плагину файл или ссылку, открытые в Windows |
| [QuantumHub.MarkdownViewer](../companions/QuantumHub.MarkdownViewer/README.md) | Markdown Viewer | Окно с документами. Его запускает Windows, хаб ему не нужен |
| [QuantumHub.PresenceHud](../companions/QuantumHub.PresenceHud/README.md) | Presence | Строка статусов над панелью задач |
| [QuantumHub.VrChatPanel](../companions/QuantumHub.VrChatPanel/README.md) | VRChat Chatbox | Мини-окно для статуса и сообщений |
| [QuantumHub.VrDashboard](../companions/QuantumHub.VrDashboard/README.md) | SteamVR Dashboard | Панель в меню SteamVR |
| [QuantumHub.MobileMirror](../mobile/README.md#общее-окно) | Mobile Screen, Mobile Camera | Окна с экраном и камерой телефона |

### Внешние плагины и проверка

| Проект | Что это | Подробнее |
|---|---|---|
| `QuantumHub.Sample.ExternalConsole` | Консольный внешний плагин на C#, он же замер скорости | [README](../samples/QuantumHub.Sample.ExternalConsole/README.md) |
| [`mobile`](../mobile/README.md) | Приложение для Android и общий с плагином Mobile протокол | [README](../mobile/README.md) |
| `samples/python` | Клиент на Python без зависимостей. Доказывает, что протокол не привязан к .NET | [README](../samples/python/README.md) |
| `QuantumHub.Tests` | Тесты, в том числе с настоящим хабом и настоящим IPC | [README](../tests/QuantumHub.Tests/README.md) |
| `scripts` | Сборка установки и генерация этого сайта | [README](../scripts/README.md) |

## Откуда взялись твои проекты

Твоё разделение на `Contracts` и `ProtoMemProtocol` оказалось правильным и осталось. Внутри поменялось всё,
но граница «контракты отдельно, реализация транспорта отдельно» — та самая, на которой всё держится.
Подробно о том, что и почему изменилось, рассказывает статья [Приёмы в коде](TECHNIQUES.md).
