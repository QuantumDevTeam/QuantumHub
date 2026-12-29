# Discord Remote

Id: `qh.discord.remote`. Вид: папка с манифестом. Предоставляет `discord.remote`, зависит от `discord.ipc`.

Пульт Discord — апп для [ядра Discord](../QuantumHub.Plugin.Discord/README.md). Со своим приложением Discord открывает сессию в ядре и
даёт всё, что связано с голосом: пользователя, мьют, звук, канал с участниками, кто говорит, пинг, демку, авторизацию и
переподключение. Пользуются им кнопки на странице, ссылки `quantumhub://` и другие плагины, например панель
[SteamVR Dashboard](../QuantumHub.Plugin.VrDashboard/README.md).

## Настройка

1. Создай приложение на [discord.com/developers](https://discord.com/developers/applications).
2. В разделе OAuth2 скопируй Client ID и Client Secret в настройки пульта и добавь Redirect `http://127.0.0.1`.
3. Scope можно вставить как удобно: ссылку из OAuth2 → URL Generator целиком (Client ID и Redirect URI пульт возьмёт из неё же),
   строку `rpc+rpc.voice.read` или список через пробел. По умолчанию:
   `rpc rpc.voice.read rpc.voice.write rpc.screenshare.read rpc.screenshare.write identify`.
4. Нажми «Авторизовать» на странице пульта и подтверди в окне Discord. Если стоит плагин Notifications, пульт сам один раз
   предложит это окошком с кнопкой, когда Discord подключится, а сохранённого доступа нет или он устарел. Пока ядро пробует
   сохранённый токен, окошка нет.

Discord считает голосовое RPC закрытым: работать с ним могут только владелец приложения и его тестеры. Для своего приложения этого хватает.
Если Discord откажет в авторизации из-за scope демки, убери `rpc.screenshare.*`: всё остальное будет работать.

После обновления с Discord 1.x пульт один раз сам забирает Client ID и Secret из старых настроек ядра. Авторизоваться придётся заново.

## Демка

| | Как | Что нужно |
|---|---|---|
| Идёт ли твоя демка | Событие `SCREENSHARE_STATE_UPDATE` | `rpc.screenshare.read` |
| Показать окно программы | Команда `TOGGLE_SCREENSHARE` с `pid` | `rpc.screenshare.write` |
| Выключить свою | Команда `TOGGLE_SCREENSHARE` | `rpc.screenshare.write` |
| Перестать смотреть чужую | Перезаход в канал | ничего |

Обе возможности Discord не документирует, их нашли другие проекты. Команда переключает, поэтому пульт шлёт её, только когда точно знает,
что демка идёт: иначе Discord открыл бы окно выбора экрана. Discord сообщает о демке только при её смене, поэтому если она шла до запуска
пульта, состояние неизвестно. Тогда, как и при отказе команды, пульт перезаходит в канал.

С `pid` та же команда включает демку, а идущую переводит на другую программу на ходу. Работает это только с программами, которые Discord сам
считает запущенными играми. Остальные надо один раз добавить: Настройки → Зарегистрированные игры. Для незнакомой программы Discord не
вернёт ошибку, а выключит демку. Запущенную программу он замечает не сразу, а через несколько секунд. Экран и обычные окна по `pid` не
показать, поэтому и вернуться к ним нельзя.

Для чужой демки у Discord нет ни команды, ни события, и кто из участников стримит, сторонним программам он не сообщает. Остаётся выйти из
канала и сразу зайти обратно: это закрывает и чужую демку, и твою, а собеседники на секунду видят, что ты вышел. Перезаход можно
запретить в настройках: тогда пульт вернёт ошибку.

## API

Адрес `cap:discord.remote`, формат JSON.

| Метод | Запрос | Ответ |
|---|---|---|
| `remote.state` | нет | `{ connected, authorized, user, userId, muted, deafened, channel, voiceState, pingMs, averagePingMs, streaming, streamPid, status }` |
| `voice.mute` | `{ "value": true }`, без значения переключает | `{ outcome }` |
| `voice.deafen` | `{ "value": true }`, без значения переключает | `{ outcome }` |
| `channel.join` | `{ "channelId": "..." }` | `{ outcome }` |
| `channel.leave` | нет | `{ outcome }` |
| `stream.start` | `{ "pid": 1234 }` | `{ outcome }` |
| `stream.stop` | нет | `{ outcome }` |
| `stream.leave` | нет | `{ outcome }` |
| `authorize` | нет | Окно разрешения в Discord |
| `reconnect` | нет | Переподключиться |

`channel` — `{ id, name, guildId, guildName, members }`, участник — `{ id, name, muted, deafened, speaking }`. `outcome`: `done`,
`nothing`, если делать было нечего, или `rejoined`, если пришлось перезайти в канал. Без связи или авторизации приходит ошибка
`FailedPrecondition` с понятным текстом.

| Событие | Тело |
|---|---|
| `discord.remote.changed` | Как у `remote.state` |

```csharp
await bus.CallAsync("cap:discord.remote", "voice.mute", HubPayload.Json(new { value = true }));
```

## Ссылки

```text
quantumhub://run/qh.discord.remote/mute
quantumhub://run/qh.discord.remote/deafen?state=on
quantumhub://run/qh.discord.remote/leave
quantumhub://run/qh.discord.remote/stream-stop
quantumhub://run/qh.discord.remote/stream-leave
```

## Важно

На настоящем Discord пульт ещё не проверялся. Демка устроена по опыту проектов, которые с ней уже работали:
[system-bridge](https://github.com/timmo001/system-bridge/pull/4419), [LoupixDeck.Plugin.Discord](https://github.com/RadiatorTwo/LoupixDeck.Plugin.Discord)
и справочник [Discord Userdoccers](https://docs.discord.food/topics/rpc).

## Меню в трее

Микрофон, звук и выход из канала доступны из меню значка QuantumHub.
