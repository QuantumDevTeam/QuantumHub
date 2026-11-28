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
   `link.hello` с секретом. Другой сертификат или забытый на ПК телефон — сопряжение заново.

Кадры: `uint32` длина little-endian и `LinkFrame`. Запросы с ответами идут в обе стороны, события без ответа, потоки
(`STREAM`) — куски видео с номером потока. Потоковых кадров в очереди держится не больше трёх: если Wi-Fi не успевает,
старые выбрасываются, чтобы картинка не отставала.

## API для плагинов на ПК

Всё через `cap:mobile.link`, тела в JSON.

| Метод | Что делает |
|---|---|
| `mobile.devices` | Сопряжённые телефоны: id, имя, модель, в сети ли, что умеют (`features`) |
| `mobile.call` | `{ device, method, body, timeoutSeconds }` → ответ телефона как есть |
| `mobile.forget` | `{ device }` — забыть телефон |
| `mobile.status` | Порт, имя, отпечаток, адреса ПК |

| Топик | Тело |
|---|---|
| `mobile.device.online`, `mobile.device.offline` | телефон |
| `mobile.event` | `{ device, topic, body }` — событие телефона, например `screen.stopped` |
| `mobile.stream.<device>.<n>` | кадр потока, тип в `contentType`, например `image/jpeg` |
| `mobile.stream.ended` | `{ device, stream }` |

Методы `link.*` служебные, `mobile.call` их не пропускает.

### Общее окно

Апп, которому нужно окно для потока, запускает `companion\QuantumHub.MobileMirror.exe` через `CompanionProcess` и
публикует `mobile.view.opened` с `{ owner, key, title, topic, width, height, rotation, mirror }`. Закрыл пользователь
окно — придёт вызов `view.close` с `{ key }` на `owner`. Закончил показ сам — `mobile.view.closed` с `{ owner, key }`.
Запустившись, окно публикует `mobile.view.ready`, и аппы объявляют свои показы заново.

## Функции телефона

| Функция | Методы | Что нужно на телефоне |
|---|---|---|
| `device.info` | `device.info` → имя, модель, Android, батарея | ничего |
| `screen` | `screen.start {maxSize, fps, quality}` → `{stream, width, height}`, `screen.stop`; события `screen.stopped`, `screen.resized` | согласие на запись экрана каждый раз |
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
