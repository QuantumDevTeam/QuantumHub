# Mobile Screen

Экран телефона в окне на ПК. Апп для [Mobile](../QuantumHub.Plugin.Mobile/README.md): зовёт `screen.start` на телефоне и
показывает кадры в общем окне `QuantumHub.MobileMirror`.

Предоставляет `mobile.screen`: `screen.open {device}`, `screen.close {device}`, `screen.sessions`. События
`mobile.screen.opened` и `mobile.screen.closed`.

Настройки: длинная сторона кадра, кадры в секунду, качество JPEG. Телефон каждый раз спрашивает согласие на запись экрана.

## Меню в трее

Телефоны в сети появляются в меню значка QuantumHub: там можно показать и остановить экран.
