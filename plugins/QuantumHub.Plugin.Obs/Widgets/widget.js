// Общее для виджетов: опрос плагина, вид карточки и цвета по картинке.
const preview = new URLSearchParams(location.search).has("preview");

/** Опрашивает адрес. Хаб закрыли: после нескольких неудач apply получит null. */
function poll(url, apply) {
  let failures = 0;
  const tick = async () => {
    try {
      const reply = await fetch(url);
      if (!reply.ok) throw new Error(reply.status);
      const state = await reply.json();
      failures = 0;
      apply(state);
    } catch {
      if (++failures === 4) apply(null);
    }
    setTimeout(tick, 500);
  };
  tick();
}

/** Применяет настройки вида. */
function applyLook(look) {
  document.body.classList.toggle("left", look.side === "left");
  for (const card of document.querySelectorAll(".card")) card.style.setProperty("--alpha", look.opacity);
}

/** Красит карточку по картинке: тёмный фон из среднего цвета и яркая полоса из самого насыщенного. */
function paint(card, image, colors) {
  card.style.removeProperty("--back");
  card.style.removeProperty("--accent");
  if (colors !== "picture" || !image.naturalWidth || image.hidden) return;

  const size = 12, canvas = document.createElement("canvas");
  canvas.width = canvas.height = size;
  const context = canvas.getContext("2d", { willReadFrequently: true });
  context.drawImage(image, 0, 0, size, size);
  const data = context.getImageData(0, 0, size, size).data;

  const sum = [0, 0, 0];
  let best = [255, 255, 255], bestScore = 0;
  for (let i = 0; i < data.length; i += 4) {
    const color = [data[i], data[i + 1], data[i + 2]];
    color.forEach((value, n) => sum[n] += value);
    const max = Math.max(...color), score = (max - Math.min(...color)) * max;
    if (score > bestScore) [best, bestScore] = [color, score];
  }

  // Белый текст должен читаться на любом фоне, а полоса — быть видна на тёмном.
  const back = sum.map(value => value / (size * size));
  const dim = Math.min(1, 62 / Math.max(...back, 1));
  const lift = 235 / Math.max(...best, 1);
  card.style.setProperty("--back", back.map(value => Math.round(value * dim)).join(", "));
  card.style.setProperty("--accent", best.map(value => Math.min(255, Math.round(value * lift))).join(", "));
}
