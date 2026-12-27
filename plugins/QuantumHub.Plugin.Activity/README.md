# User Activity

Id: `qh.activity`. Вид: папка с двумя DLL, сервис и [UI](../QuantumHub.Plugin.Activity.Ui/README.md). Предоставляет
возможность `user.activity`.

Мини-плагин, который знает, чем занят пользователь. Сам ничего не делает с этим знанием: им пользуются другие плагины.

## API

Адрес `cap:user.activity`, формат JSON.

| Метод | Запрос | Ответ |
|---|---|---|
| `window.current` | нет | `{ process, title, processId, unixMs }` |
| `idle.get` | нет | `{ idleSeconds, isIdle }` |
| `vr.get` | нет | `{ active }` |
| `process.list` | `{ "names": ["VRChat"] }` | Те из них, что запущены |
| `process.watch` | `{ "names": ["VRChat"] }` | Начать следить, события приходят ниже |

| Событие | Тело |
|---|---|
| `activity.window.changed` | Как у `window.current` |
| `activity.title.changed` | Как у `window.current`: окно то же, `title` новый. `unixMs` — когда окно стало активным |
| `activity.process.changed` | `{ name, running }` |
| `activity.idle.changed` | Как у `idle.get` |
| `activity.vr.changed` | Как у `vr.get` |

Наблюдение живёт, пока работает плагин. Если клиент подключается заново, он повторяет `process.watch`.

## Как это работает

- Смену окна и его заголовка сообщает сама Windows через `SetWinEventHook`, без опроса.
- О заголовке плагин сообщает не чаще двух раз в секунду. Последний заголовок при этом не теряется.
- Простой считается через `GetLastInputInfo`. Глобальных хуков клавиатуры нет, поэтому ввод плагин не видит.
- Процессы проверяются раз в две секунды и только те, за которыми попросили следить.
- VR определяется по процессам из настройки, по умолчанию SteamVR. Другой рантайм добавляется одной строкой.

Настройка `includeTitle` отключает чтение и передачу заголовков: в них бывает личное.
