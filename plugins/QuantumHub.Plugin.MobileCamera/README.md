# Mobile Camera

Камера телефона на ПК. Апп для [Mobile](../QuantumHub.Plugin.Mobile/README.md): зовёт `camera.start` на телефоне и показывает
кадры в общем окне `QuantumHub.MobileMirror`.

Предоставляет `mobile.camera`: `camera.open {device, camera}` (`back`, `front` или id), `camera.close {device}`,
`camera.sessions`. События `mobile.camera.opened` (в теле топик кадров, размер, поворот сенсора и `mirror`) и
`mobile.camera.closed`. Кадры JPEG идут в `mobile.stream.<device>.<n>` и доступны любому плагину — так к ним подключится
виртуальная веб-камера.

Кадр по умолчанию горизонтальный, как у веб-камеры. «Поворачивать как телефон» разворачивает его по датчику.

## Меню в трее

Телефоны в сети появляются в меню значка QuantumHub: там включается и выключается камера, выбранная в настройках.
