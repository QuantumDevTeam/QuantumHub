# Как написать плагин

## DLL-плагин

Проект:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>
  <ItemGroup>
    <!-- Хаб даёт контракты сам. Своя копия сломала бы совпадение типов. -->
    <ProjectReference Include="..\QuantumHub.Contracts\QuantumHub.Contracts.csproj">
      <Private>false</Private>
      <ExcludeAssets>runtime</ExcludeAssets>
    </ProjectReference>
  </ItemGroup>
</Project>
```

Класс:

```csharp
[HubPlugin]
public sealed class AudioSwitcher : IHubPlugin, IUiProvider
{
    public Task StartAsync(IPluginContext context, CancellationToken token)
    {
        context.Bus.Handle("audio.switch", (request, _) =>
        {
            var device = request.Payload.AsText();
            context.Config.Set("lastDevice", device);
            context.Ui.Set("current", device);
            return ValueTask.FromResult(HubPayload.Empty);
        });
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken token) => Task.CompletedTask;

    public IEnumerable<UiPage> GetPages()
    {
        yield return Ui.Page("main", "Звук", "E767",
            Ui.KeyValue("Сейчас", "current"),
            Ui.Button("vr", "На VR-гарнитуру", accent: true));
    }

    public void OnUiEvent(UiEvent e) { /* e.NodeId == "vr" */ }
}
```

Всё, что даёт хаб, лежит в `IPluginContext`:

| | |
|---|---|
| `Bus` | вызовы, события, свои методы, разрешение зависимостей |
| `Config` | настройки: хранит хаб, значения по умолчанию из манифеста |
| `Paths` | папка установки, личные данные, кеш |
| `Logger` | журнал, виден в GUI |
| `Ui` | состояние, к которому привязан интерфейс |
| `Manifest` | свой манифест |

## Манифест

`plugin.jsonc` рядом с DLL. Обязательны только `id` и `version`.

```jsonc
{
  "id": "acme.audio",              // латиница, цифры, точки, дефисы
  "name": "Audio Switcher",
  "version": "1.0.0",
  "description": "Switches the sound to VR",
  "author": "Acme",
  "icon": "embedded:icon.png",     // или файл рядом, ресурс другой DLL, имя из хранилища: см. «Иконки и ресурсы»
  "folder": "Phone/Phone plugins", // необязательно: куда лечь при автоматической раскладке. Перевод — folder в locales

  "hub": ">=1.0.0 <2.0.0",         // какие версии хаба подходят, по умолчанию любые

  "activation": "startup",         // или "onDemand": грузится, когда понадобится

  "service": { "assembly": "Acme.Audio.dll" },   // "type" не нужен, есть [HubPlugin]
  "ui": { "assembly": "Acme.Audio.Ui.dll" },     // необязательно, нативный интерфейс

  "companions": ["companion/Acme.Window.exe"],   // необязательно, внешние программы плагина

  "provides": [ { "name": "audio.routing", "version": "1.0.0" } ],

  "dependencies": [
    { "id": "qh.activity", "version": ">=1.0.0" },
    { "capability": "system.specs", "optional": true, "when": "lazy" }
  ],

  // Этого достаточно, чтобы в GUI появилась страница настроек.
  "settings": [
    { "key": "autoSwitch", "type": "bool", "title": "Switch automatically", "default": true },
    { "key": "volume", "type": "number", "title": "Volume", "default": 50, "min": 0, "max": 100 },
    { "key": "mode", "type": "choice", "title": "Mode", "options": ["a", "b"], "default": "a" },
    { "key": "apps", "type": "list", "group": "Programs", "title": "List", "default": ["chrome", "discord"] }
  ]
}
```

Типы настроек: `string`, `secret` (скрытый ввод), `bool`, `number` (с `min` и `max` станет ползунком), `choice` и `list`, по строке на значение. `group`
объединяет настройки под общим заголовком. Читаются они как обычно: `Config.Get<List<string>>("apps")`.

Настройки, API и внешние части необязательны. Плагин объявляет только то, что ему нужно.

Пакет, в котором нет сборки из `service` или `ui` либо программы из `companions`, хаб не установит и назовёт недостающий файл. Прежняя версия при этом
продолжит работать.

Версии: `*`, `1.2.3`, `>=1.0.0 <2.0.0`, `^1.2.0`, `~1.2.0`.

## Перезапуск зависимости

Когда перезапускают плагин, от которого ты зависишь, твой плагин продолжает работать. Подписки на месте, а вызовы на это время просто ждут. Если ты передал зависимости что-то, что она держит в памяти, или запомнил её состояние, реализуй `IDependencyAware`:

```csharp
public Task OnDependencyRestartedAsync(string providerId, CancellationToken token) =>
    _context.Bus.CallAsync("cap:user.activity", "process.watch", names, token: token).AsTask();
```

Метод вызывается для всех зависимостей, включая необязательные.

## Ссылки

Плагин может объявить действия, которые запускаются ссылкой `quantumhub://run/<id>/<действие>?параметр=значение`:

```jsonc
"links": [ { "action": "mute", "title": "Microphone", "description": "Toggles the mute." } ]
```

Тексты переводятся в блоке `locales`, в разделе `links`. Действие приходит в метод `link.run`:

```csharp
context.Bus.Handle(HubLink.RunMethod, async (request, _) =>
{
    var link = request.Payload.AsProto<LinkRunRequest>();
    await RunAsync(link.Action, link.Params);
    return HubPayload.Empty;
});
```

Ссылку может составить кто угодно, поэтому параметры нужно проверять, а опасные действия не объявлять вовсе. Подробнее в статье [Управление извне](AUTOMATION.md).

## Методы для нейронок и скриптов

Опиши методы, которые полезно звать снаружи, и их покажет `quantumhub tools`. Нейронка узнает о них сама, отдельной подсказки для твоего плагина не нужно.

```jsonc
"tools": [
  { "method": "lamp.get", "description": "The state of the lamp.", "returns": "{ on, level }" },
  { "method": "lamp.set", "description": "Turns the lamp on or off.",
    "parameters": [
      { "name": "on", "type": "boolean", "required": true },
      { "name": "level", "type": "number", "description": "0..1" } ] },
  { "method": "lamp.say", "description": "Shows a text to everyone in the room.", "text": "the message", "ask": true }
],
"events": [ { "topic": "lamp.changed", "description": "The lamp changed, same body as lamp.get." } ]
```

- Тексты пишутся на английском и не переводятся: их читает программа.
- `parameters` — поля JSON-запроса, `text` — тело простым текстом. Нужно что-то одно или ничего.
- `ask` ставь, если действие увидят другие люди или его трудно отменить. Нейронка сначала спросит пользователя. Хаб ничего не запрещает, это только пометка.
- Служебные методы, которые зовут лишь твои же окна, описывать не нужно.

## Иконки и ресурсы

Картинку в манифесте можно задать четырьмя способами:

| Запись | Откуда |
|---|---|
| `icon.png` | файл в папке плагина |
| `embedded:icon.png` | ресурс своей сборки |
| `Acme.Assets.dll!icon.png` | ресурс любой другой DLL из папки плагина. Код из неё не запускается |
| `icons:music/note` | хранилище плагина [Icons](../plugins/QuantumHub.Plugin.Icons/README.md): общий набор, иконки других плагинов, картинки пользователя |

Поле `icons` кладёт картинки плагина в это же хранилище. На своей странице иконку показывает узел `icon`, а выбрать её даёт `Ui.IconPicker`.
Файл выбирает `Ui.FilePicker`: он открывает окно Windows и присылает путь событием `changed`.

## Файлы и ссылки

Плагин может открывать свой тип файлов и свои ссылки прямо из Windows. Он объявляет их в полях `files` и `schemes`, а включает их пользователь
на странице плагина [File Types](../plugins/QuantumHub.Plugin.FileTypes/README.md). Файл уходит плагину в метод `file.open` или сразу в стороннюю программу.

Плагину, у которого есть только `files`, `schemes` или `icons`, поле `service` не нужно: он целиком состоит из манифеста и картинок.

## Меню в трее

Плагин может добавить пункты в меню значка QuantumHub. Они собираются в подменю с именем плагина, а пользователь в настройках
скрывает лишние и меняет порядок.

```jsonc
"tray": [
  { "type": "toggle", "id": "sending", "title": "Send to VRChat", "bind": "config:sending" },
  { "type": "button", "id": "panel", "title": "Open the mini window" },
  { "type": "list", "id": "manual", "title": "Manual statuses" }
]
```

| Тип | Что делает |
|---|---|
| `toggle` | Галочка. `bind` указывает на настройку типа `bool`, значение меняет сам хаб, плагин узнаёт о нём из `Config.Changed`. |
| `button` | Приходит в `OnUiEvent`: `NodeId` равен `id` пункта, событие `click`. Подойдёт id кнопки, которая уже есть на странице. |
| `list` | Строки отдаёт сам плагин, когда меню открывают. Его `title` виден только в настройках. |

Для `list` нужны два метода. Меню ждёт строки 0,4 секунды, поэтому отвечать надо из памяти:

```csharp
context.Bus.Handle(TrayMethods.Items, (_, _) => ValueTask.FromResult(HubPayload.Json(new[]
{
    new { id = "away", title = "Отошёл", @checked = true }, // без checked строка будет без галочки
})));
context.Bus.Handle(TrayMethods.Run, (request, _) =>
{
    var run = request.Payload.AsProto<TrayRunRequest>(); // EntryId и какой должна стать галочка
    ...
});
```

Названия переводятся в блоке `locales`: `"tray": { "sending": "Отправлять в VRChat" }`. Старый хаб пункты трея просто не покажет.

## Пульт на телефоне

Отдельный плагин для телефона писать не нужно. Обычный плагин на ПК наследует `PhonePanelPlugin`, и его пульт появляется в приложении QuantumHub
Mobile сам. Пульт состоит из плиток: кнопки, переключатели, ползунки, списки, поля ввода, картинки. Нажатия приходят плагину. Виды плиток
и пример описаны в [mobile/README.md](../mobile/README.md#пульты), готовый небольшой плагин —
[Mobile VR](../plugins/QuantumHub.Plugin.MobileVr/MobileVrPlugin.cs).

Уведомление в шторке телефона показывает вызов `notices.show` у `cap:mobile.link`: с картинкой, кнопками, полосой хода или видом плеера, см.
[Уведомления](../mobile/README.md#уведомления). А обычные уведомления через `ui.notifications` повторяет на телефоне плагин Mobile Notifications.

Свой код на телефоне плагин запустить не может. Экран, камера и сведения о телефоне доступны через `mobile.call`, а новая
функция телефона добавляется в само приложение.

## В каком виде поставлять

| Вид | Как | Пример |
|---|---|---|
| Папка | `plugins/<id>/` с `plugin.jsonc` | UUID Backend |
| Одна DLL | манифест встроен как ресурс с `LogicalName="plugin.jsonc"` | System Specs |
| Архив | `.qhp` или `.zip` с содержимым папки | `artifacts/release/plugins` |

Пользователю удобнее всего `.qhp`: установщик связывает этот тип файлов с QuantumHub, и плагин ставится двойным щелчком.
Ещё файл можно перетащить в окно на страницу «Плагины», нажать там кнопку, вызвать `hub.plugins.install` или положить
его в папку `plugins` перед запуском хаба. Перезапускать хаб не надо. Если не хватает зависимости, плагин встанет и подождёт её.

Установленный так плагин переживает обновление программы, а встроенные заменяются версиями из установщика.

## Язык

Программа говорит на русском и английском: берётся язык системы, а в настройках его можно сменить. Текст в коде плагина пишется парой:

```csharp
Ui.Button("start", Loc.T("Включить", "Turn on"));
```

`GetPages` вызывается при каждом открытии страницы, поэтому страницы переводятся сами. Если плагин уже показал текст через
`Ui.Set`, он может отправить его заново в `OnLanguageChanged`. Иначе текст сменится при следующем обновлении.

Основа манифеста — на английском: её видят все, для кого нет перевода. Остальные языки идут в блоке `locales`, и ключи в нём (названия
разделов) тоже английские. Что в переводе не указано, показывается как в основе:

```jsonc
"locales": {
  "ru": {
    "description": "Не даёт шлему заснуть.",
    "groups": { "Headset": "Шлем" },
    "settings": {
      "mode": { "title": "Режим", "description": "Как работает.", "options": { "fast": "Быстрый" } }
    }
  }
}
```

Подписи вариантов типа `choice` задаются полем `optionLabels`, а в конфиг всегда пишется значение.

## Папка плагина

Поле `folder` подсказывает, где плагину место: `"VR"` или с вложением до трёх папок, `"Phone/Phone plugins"`. Читает его только
команда «Разложить автоматически», и только для плагинов без папки: сам плагин никуда не перемещается, а выбор пользователя важнее.
Без этого поля плагин остаётся в общем списке. Папки различаются по названию, поэтому слишком общее, вроде «Плагины», лучше не брать.

## Декларативный UI

Помощники лежат в `QuantumHub.Contracts.Ui.Ui`.

| Узел | Свойства | Заметки |
|---|---|---|
| `stack` | `orientation`, `spacing` | контейнер |
| `card` | `title`, `description` | контрол из первого потомка встанет справа |
| `text` | `text`, `style`: `title`, `subtitle`, `body`, `caption`, `mono` | |
| `keyvalue` | `key`, `value` | |
| `button` | `label`, `style`: `accent` | событие `click` |
| `toggle`, `textbox`, `number`, `slider`, `choice` | `value`, `placeholder`, `min`, `max`, `options` | событие `changed` |
| `status` | `text`, `detail`, `level`: `ok`, `busy`, `warning`, `error`, `off` | состояние в одну строку, потомки становятся кнопками справа |
| `items` | `items`, `empty` | список строк `UiItem`: значок, подпись, шкала уровня, ползунок, галочка. События `click` с id строки и `changed` с `UiItemValue` |
| `media` | `title`, `subtitle`, `detail`, `state`, `position`, `duration`, `cover`, `source` | карточка трека. `source` — метод плагина с файлом обложки. Событие `click`: `previous`, `toggle`, `next` |
| `bubble` | `text`, `name`, `empty` | облачко с текстом, как в VRChat |
| `infobar` | `title`, `message`, `severity` | |
| `progress` | `value` | без значения крутится бесконечно |
| `icon` | `value`, `reset`, `size` | картинка плагина или имя из хранилища. С `id` её можно сменить: событие `changed` с новым именем, пустая строка значит «как было». `size` — сторона, обычно 32 |
| `copy` | `text` | текст и кнопка «Копировать» |
| `web` | `url`, `height` | страница, которую отдаёт сам плагин. Только `http://localhost` |
| `separator` | | |

У `choice` со свойством `style`: `segments` все варианты видны сразу, кнопками в ряд. Любой узел прячет привязка `visible` со
значением `false`.

Состояние показывай строкой `status`, а не карточкой с текстом: карточка займёт две строки. Списки обновляются на месте, поэтому
уровни можно присылать несколько раз в секунду, пока открыта страница:

```csharp
Ui.Status("link", Ui.Button("reconnect", Loc.T("Переподключить", "Reconnect"))),
Ui.Items("devices", "devices", Loc.T("Устройств нет", "No devices"))

context.Ui.SetStatus("link", UiLevel.Ok, Loc.T("Подключено", "Connected"), "42 ms");
context.Ui.SetItems("devices", [new UiItem(id, name) { Icon = "E720", Level = 0.4, Mark = 0.1, Selected = true, Clickable = true }]);
```

Вкладку «Настройки» хаб строит из манифеста сам и всегда ставит последней.

Свойства `status`, `items`, `media`, `bubble`, `text`, `keyvalue`, `value` у полей ввода и `label` у кнопки можно привязать к ключу
состояния: `Ui.BoundText("value")` меняется от
`context.Ui.Set("value", ...)`. Привязка к `config:<ключ>` читает и пишет настройку напрямую, и код
плагина для этого не нужен вообще.

## Нативный UI

Отдельная сборка с классом `INativePluginPage`, ссылка на `QuantumHub.Ui.Contracts` с
`Private=false`. Пример: `plugins/QuantumHub.Plugin.Activity.Ui`. Страницы собирай кодом:
скомпилированный XAML в динамически загруженной сборке рассчитывает на ресурсы приложения.

## Обновление, пока страница открыта

Узел `Ui.Live("id", 2000)` не виден на странице, но сообщает плагину, что её смотрят: приходят события `opened`, `tick` через
каждый интервал и `closed`. Пока окно свёрнуто в трей, `tick` не приходит. Так данные обновляются сами и только когда нужны:

```csharp
public void OnUiEvent(UiEvent uiEvent)
{
    if (uiEvent.NodeId == "live" && uiEvent.Event != "closed") Refresh();
}
```

## Окна из плагина

Хаб работает без окон, поэтому окно живёт в отдельном приложении. Плагин запускает его через `CompanionProcess`, а приложение
подключается к хабу через `HubClient` и получает имя экземпляра в аргументе `--instance`. Пример: `companions/QuantumHub.VrChatPanel`.

Если нужно только сообщить что-то пользователю, своё окно не нужно: вызови `cap:ui.notifications`.

Окно, которому не место в записи экрана, прячется через `CaptureGuard`. Режим (`never`, `always`, `obs`) плагин хранит в своей настройке, а о
запуске OBS узнаёт сам. Спрятать окно может только программа, которой оно принадлежит, поэтому решение уходит в приложение вместе с состоянием:

```csharp
// Плагин. В dependencies: { "capability": "obs.studio", "optional": true, "when": "lazy" }
_capture = new CaptureGuard(context, Publish);
await _capture.StartAsync(token);
var hidden = _capture.Hides(context.Config.Get("capture", CaptureGuard.WithObs));

// Приложение с окном.
WindowCapture.Hide(new WindowInteropHelper(this).Handle, state.HideFromCapture);
```

## SDK

Вместе с релизом выходят пакеты NuGet, папка `sdk`: `QuantumHub.Contracts` для DLL-плагина и `QuantumHub.Client` для внешнего. Что в них меняется и как, описано в [политике версий](Versioning.md).

## Внешний плагин на .NET

```csharp
var client = await HubClient.ConnectAsync(new HubClientOptions
{
    ClientId = "acme.linecounter.rider",
    Version = "1.0.0",
    AutoReconnect = true,
    Dependencies =
    [
        new Dependency { Id = "acme.linecounter", Version = ">=1.0.0" },
        new Dependency { Capability = "system.specs", Optional = true, When = "lazy" },
    ],
});

await client.CallAsync("acme.linecounter", "lines.add", HubPayload.Json(new { file, count }));
```

`HubRejectedException` приходит, если обязательной зависимости нет, а в `Dependencies` указано, чего
именно. `client` — такой же `IHubBus`, как `context.Bus` у DLL-плагина.

Внешний плагин тоже может показывать интерфейс: для этого достаточно обработать `ui.get` и `ui.event`.

## Внешний плагин на другом языке

См. [PROTOCOL.md](PROTOCOL.md) и рабочий пример `samples/python/hub_client.py`.
