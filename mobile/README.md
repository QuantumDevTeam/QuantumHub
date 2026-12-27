# QuantumHub Mobile

Телефон на Android как часть QuantumHub. Основа — хаб на ПК: что делать с телефоном, решают плагины там, а приложение на
телефоне только исполняет. Похоже на то, как GUI и внешние плагины подключаются к хабу, только по сети и через одно узкое
место — плагин `qh.mobile`.

```mermaid
flowchart LR
    subgraph phone["Телефон"]
        F["Функции: screen, camera, device.info"] --> L["LinkService"]
    end
    subgraph pc["ПК: QuantumHub.Service"]
        M["qh.mobile<br/>сопряжение, связь"]
        S["qh.mobile.screen"] -- "mobile.call" --> M
        C["qh.mobile.camera"] -- "mobile.call" --> M
        M -- "mobile.stream.*" --> V
    end
    V["QuantumHub.MobileMirror<br/>окна"]
    L <-- "TLS, кадры LinkFrame" --> M
```

## Что где

| Часть | Что это |
|---|---|
| [`contracts/mobile/link.proto`](../contracts/mobile/link.proto) | Всё, что идёт между телефоном и хабом |
| [`QuantumHub.Mobile.Protocol`](QuantumHub.Mobile.Protocol) | Общий код обеих сторон: кадры, соединение, сопряжение, поиск. Без Windows и без Android, поэтому проверяется тестами на ПК |
| [`QuantumHub.Mobile.App`](QuantumHub.Mobile.App) | Приложение на .NET for Android |
| [`qh.mobile`](../plugins/QuantumHub.Plugin.Mobile/README.md) | Ядро на ПК: держит телефоны, своих функций не имеет |
| [`qh.mobile.screen`](../plugins/QuantumHub.Plugin.MobileScreen/README.md) | Экран телефона в окне |
| [`qh.mobile.camera`](../plugins/QuantumHub.Plugin.MobileCamera/README.md) | Камера телефона в окне и для других плагинов |
| [`QuantumHub.MobileMirror`](../companions/QuantumHub.MobileMirror) | Общее окно для потоков всех аппов |

## Сборка

Нужен свой .NET с workload android, JDK и Android SDK. Скрипт ставит всё в одну папку, системный .NET не трогает и прав
администратора не просит:

```powershell
.\scripts\android-setup.ps1 -Root D:\apps\AndroidDev
.\scripts\android-build.ps1 -Install -Device 192.168.1.120:5555
```

APK ложится в `artifacts\mobile`. `-Device` — телефон в `adb devices`; по Wi-Fi он подключается так: один раз по проводу
`adb tcpip 5555`, потом `adb connect <ip телефона>:5555`, и провод больше не нужен.

## Связь

1. **Поиск.** Телефон шлёт широковещательный UDP на порт 47821, хаб отвечает именем, портом TCP (47820) и отпечатком
   сертификата. Адрес можно ввести и вручную.
2. **TLS.** Хаб показывает самоподписанный сертификат ECDSA P-256. Цепочки нет: доверие даёт сопряжение.
3. **Сопряжение.** Телефон обещает случайное число (`commitment`), хаб отвечает своим, телефон раскрывает своё. Обе
   стороны считают шестизначный код из отпечатка сертификата, каким его видит телефон, id телефона и обоих чисел.
   Пользователь сверяет код и подтверждает на обеих сторонах. Если посередине кто-то стоит, телефон видит его
   сертификат, и коды не совпадут, а подогнать их нельзя: своё число он выбирает, не зная числа телефона.
4. **Дальше.** Телефон помнит отпечаток хаба и секрет на 32 байта, хаб — только хеш секрета. Каждое подключение —
   `link.hello` с секретом. Если телефон забыли на ПК, сопрягать его надо заново. Чужой сертификат по знакомому адресу
   ничего не стирает: в чужой сети там может быть чужой ПК.
5. **Переподключение.** Телефон ждёт сигнала системы о Wi-Fi и подключается сразу, как вернулся в сеть. Сначала пробует
   последний адрес, потом ищет свой ПК по id. Пока сеть есть, а ПК молчит, паузы растут от 2 до 30 секунд. Без Wi-Fi он
   пробует раз в две минуты: ПК может быть подключён к точке доступа телефона. Кнопка «Переподключиться» и открытие
   приложения паузу пропускают.

Кадры: `uint32` длина little-endian и `LinkFrame`. Запросы с ответами идут в обе стороны, события без ответа, потоки
(`STREAM`) — куски видео с номером потока. Потоковых кадров в очереди держится не больше трёх: если Wi-Fi не успевает,
старые выбрасываются, чтобы картинка не отставала. Звук идёт срочно, вне этой очереди: он лёгкий, а пропуски в нём
слышны сразу.

## API для плагинов на ПК

Всё через `cap:mobile.link`, тела в JSON.

| Метод | Что делает |
|---|---|
| `mobile.devices` | Сопряжённые телефоны: id, имя, модель, в сети ли, что умеют (`features`) |
| `mobile.call` | `{ device, method, body, timeoutSeconds }` → ответ телефона как есть |
| `mobile.forget` | `{ device }` — забыть телефон |
| `mobile.status` | Порт, имя, отпечаток, адреса ПК |
| `notices.show`, `notices.hide` | [Уведомление](#уведомления) в шторке |

| Топик | Тело |
|---|---|
| `mobile.device.online`, `mobile.device.offline` | телефон |
| `mobile.event` | `{ device, topic, body }` — событие телефона, например `screen.stopped` или `app.request` |
| `mobile.stream.<device>.<n>` | кадр потока, тип в `contentType`, например `image/jpeg` |
| `mobile.stream.ended` | `{ device, stream }` |

Методы `link.*` служебные, `mobile.call` их не пропускает.

### Просьбы с телефона

Кнопки «Показать экран на ПК» и «Камера на ПК» в приложении ничего не включают сами: телефон публикует `app.request`
с `{ feature, options }`, и это приходит плагинам как `mobile.event`. Решает и делает апп на ПК — так же, как если бы
пользователь нажал кнопку на его странице.

### Общее окно

Апп, которому нужно окно для потока, запускает `companion\QuantumHub.MobileMirror.exe` через `CompanionProcess` и
публикует `mobile.view.opened`:

| Поле | Что это |
|---|---|
| `owner`, `key` | Кто показывает и что: туда уходят вызовы окна |
| `title`, `topic`, `width`, `height` | Заголовок, топик кадров и их размер |
| `rotation`, `mirror` | Повернуть и отразить кадр |
| `audioTopic`, `audioFormat` | Звук, если есть: `audio/pcm;rate=48000;channels=2;bits=16` |
| `kind`, `commands` | `screen` или `camera` и свои кнопки аппа, например `switch` |

Окно вызывает у `owner`: `view.close {key}` — пользователь отключил показ, `view.open {key}` — подключить снова,
`view.command {key, command}` — своя кнопка. Закончил показ сам — `mobile.view.closed` с `{ owner, key }`: окно не
закрывается, а ждёт «Подключить». Тот же `owner` и `key` с новым топиком (другая камера) остаются в том же окне.
Запустившись, окно публикует `mobile.view.ready`, и аппы объявляют свои показы заново.

Крестик прячет окно в трей, показ при этом идёт. Из трея окно можно вернуть, показ отключить и подключить или выйти и
всё остановить. В окне: отключить, звук (M), другая камера, повернуть, во весь экран (F11 или двойной щелчок), в трей,
остановить и закрыть. Звук держится не дальше 250 мс от картинки: если сеть отстала, лишнее выбрасывается.

## Пульты

Телефон — ещё и «хаб в кармане»: компаньоны плагинов ПК живут в приложении как пульты. Пульт — список плиток, как на
панели SteamVR. Что на них и что делает нажатие, решает плагин на ПК; телефон только рисует и пересылает нажатия.
Поставил на ПК плагин с пультом — он появился в приложении, обновлять приложение не нужно. Готовые: Discord, музыка, звук, VRChat, статусы и
VR — плагины `qh.mobile.*` в [`plugins`](../plugins).

Свой пульт — наследник `PhonePanelPlugin` из `QuantumHub.Contracts.Mobile`. Он сам регистрируется, перерисовывает пульт по событиям и
превращает ошибки в понятный текст:

```csharp
[HubPlugin]
public sealed class LampPlugin : PhonePanelPlugin
{
    private double _light = 40;

    protected override string PanelId => "lamp";
    protected override string Title => "Лампа";

    protected override Task<IReadOnlyList<PanelTile>> BuildAsync(CancellationToken token) =>
        Task.FromResult<IReadOnlyList<PanelTile>>([
            new PanelTile("light", "Яркость", $"{_light:0}%", Size: "full") { Kind = PanelKind.Slider, Number = _light, Unit = "%" },
        ]);

    protected override Task<string?> PressAsync(PanelPress press, CancellationToken token)
    {
        if (press is { Tile: "light", Number: { } level }) _light = level; // здесь команда самой лампе
        return Task.FromResult<string?>(null);
    }
}
```

В манифесте нужна зависимость `mobile.link` от 1.1.0. Плагину не на C# то же доступно вызовами:

1. `cap:mobile.link` → `panels.register` `{ id, title, icon, order }`. После перезапуска `qh.mobile` — снова.
2. Отвечать на `panel.get` `{ id, device }` → `{ title, tiles, refreshSeconds }`, `panel.press` `{ id, tile, value, device }` → `{ message }` и, если
   есть картинки, `panel.image` `{ id, name, device }` → байты PNG или JPG. `message` телефон покажет всплывающей строкой.
3. Поменялось состояние — опубликовать `mobile.panel.changed` `{ id }`, открытый пульт перерисуется.

### Плитки

Общее у всех: `{ id, caption, value, detail, tone, enabled, size, kind }`. `tone` — `normal`, `accent` (включено, синяя) или `danger` (выключено то, что
обычно включено, красная). `size` — `half` (пары в строку) или `full`. Плитка без `id` только показывает.

| `kind` | Что это | Свои поля | Что придёт в `value` |
|---|---|---|---|
| `button` | Кнопка или просто строки | `image` — иконка слева сверху | ничего |
| `toggle` | Переключатель | `checked` | `true` или `false` |
| `slider` | Ползунок | `number`, `min`, `max`, `unit` | число, несколько раз в секунду, пока двигают |
| `progress` | Полоса | `number`, `min`, `max` | |
| `choice` | Выбор из списка | `options` | `id` варианта |
| `actions` | Ряд кнопок | `options`, у них бывает `icon` | `id` кнопки |
| `input` | Поле ввода | `hint` | текст |
| `image` | Большая картинка | `image` | ничего |
| `media` | Трек с обложкой и временем | `image`, `positionSec`, `durationSec`, `playing`, `options` | `id` кнопки |
| `header` | Заголовок раздела | | |

`options` — список `{ id, title, active, icon }`, `icon` — `play`, `pause`, `next`, `previous`, `stop` или `mic`. `image` — имя, которое придёт в
`panel.image`, либо `icons:набор/имя` из хранилища иконок. Телефон помнит картинку по имени, поэтому у новой обложки имя должно быть новым.
Незнакомый вид старое приложение показывает кнопкой.

Телефон может звать у плагина лишь `panel.get`, `panel.press` и `panel.image` и лишь для зарегистрированного пульта: больше ничего на ПК
ему не доступно. Удалили или выключили плагин — его пульты уходят сами.

## Уведомления

Любой плагин может показать уведомление в шторке телефона: `cap:mobile.link` → `notices.show`, убрать — `notices.hide` `{ id }`. То же описывает запись
`PhoneNotice` в `QuantumHub.Contracts.Mobile`.

| Поле | Что это |
|---|---|
| `id` | Своё у плагина. С тем же id уведомление заменяется |
| `title`, `text`, `imageBase64` | Содержимое |
| `actions` | До трёх кнопок `{ id, title }` |
| `progress` | Полоса, от 0 до 1 |
| `ongoing` | Висит, пока плагин не уберёт. ПК помнит его и показывает снова, когда телефон вернулся в сеть |
| `silent` | Без звука |
| `media` | Плеер вместо обычного вида: `{ positionSec, durationSec, playing }`, кнопки всегда `previous`, `play` или `pause`, `next` |
| `device` | Id телефона. Без него — на все |

Нажатие приходит событием `mobile.notice.pressed` `{ owner, id, action, device }`; события общие, поэтому сверяй `owner` со своим id. Плагин выключили —
его уведомления исчезают.

На телефоне плеер и остальные уведомления выключаются по отдельности на главном экране приложения, а звук и вид — в настройках Android.

Обычные уведомления и важное о связи (подключился, не отвечает, нет Wi-Fi) приложение хранит в ленте: последние 100, «Последние события» на главном
экране. Туда же ведёт тап по уведомлению. Постоянные в ленту не попадают. Смахнул уведомление о связи — до перезапуска службы оно не вернётся.

## Функции телефона

| Функция | Методы | Что нужно на телефоне |
|---|---|---|
| `notices` | события `notice.show`, `notice.hide` → [уведомления](#уведомления) | разрешение на уведомления (Android 13+) |
| `device.info` | `device.info` → имя, модель, Android, батарея | ничего |
| `screen` | `screen.start {maxSize, fps, quality, audio}` → `{stream, width, height, audioStream, audioFormat}`, `screen.stop`; события `screen.stopped`, `screen.resized` | согласие на запись экрана каждый раз; для звука ещё разрешение на запись звука (Android 10+) |
| `camera` | `camera.list`, `camera.start {camera, width, height, fps, quality}` → `{stream, width, height, rotation, mirror}`, `camera.stop` | разрешение на камеру |

Android не даёт включить запись экрана или камеру без человека. Если приложение не на экране, телефон показывает
уведомление, и запрос открывается по нажатию; ответ на `*.start` ждёт до 90 секунд.

Новая функция — класс `IPhoneFeature` в [`Features.cs`](QuantumHub.Mobile.App/Features.cs) и строка в `Features.Create`,
плюс апп-плагин на ПК, который её зовёт.

## Известное

- Кадры — JPEG. Просто и надёжно, но для чёткого экрана при 60 кадрах нужен H.264 (`MediaCodec`).
- Управления телефоном с ПК (мышь, клавиатура) пока нет: для этого на Android нужна служба специальных возможностей.
- Камера видна только в окне и другим плагинам. Виртуальная веб-камера Windows — отдельная работа.
- Прошивки вроде HiOS и MIUI замораживают приложение в фоне даже со службой на переднем плане. На главном экране есть
  кнопка, которая просит систему не оптимизировать батарею для QuantumHub.
- Брандмауэр Windows должен пропускать хаб в частной сети, иначе телефон его не найдёт.
