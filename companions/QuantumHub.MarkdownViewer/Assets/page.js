// #<UNRV>
// Страница документа. Разметку присылает программа, а здесь остаётся то, чему нужен браузер: схемы, цвета кода и прокрутка.
// Сообщения программе: ready, link, key, scroll, heading, misl. От программы: show, place, names.
"use strict";

const host = window.chrome.webview;
const page = document.getElementById("~page");
const dark = matchMedia("(prefers-color-scheme: dark)");
const LANGUAGES = ["powershell", "glsl", "dos", "cmake", "dockerfile"];
const MISL = ["misl", "misn"];

let version = 0;            // номер показанного документа: ответы для прошлого не нужны
let mislScope = null;
let headings = [];
let heading = null;
let userScrolled = false;
const diagrams = new Map(); // готовые схемы: при сохранении файла они не мигают
const scripts = new Map();
const waitingNames = new Map();

function load(name) {
    if (!scripts.has(name)) {
        scripts.set(name, new Promise((resolve, reject) => {
            const script = document.createElement("script");
            script.src = `/assets/lib/${name}`;
            script.onload = resolve;
            script.onerror = () => reject(new Error(name));
            document.head.append(script);
        }));
    }
    return scripts.get(name);
}

// ---- показ документа ----

async function show(message) {
    const current = ++version;
    waitingNames.clear();
    mislScope = message.misl;
    page.innerHTML = message.html;
    document.title = message.title;
    headings = [...page.querySelectorAll("h1[id], h2[id], h3[id], h4[id], h5[id], h6[id]")];
    userScrolled = false;
    place(message);
    reportHeading();

    const code = colorCode(current);
    await drawDiagrams(current);
    await code;
    // Схемы выше по странице изменили её высоту.
    if (current === version && !userScrolled) place(message);
}

function place({ scroll, anchor }) {
    if (typeof scroll === "number") scrollTo(0, scroll);
    else if (!anchor || !goTo(anchor)) scrollTo(0, 0);
}

function goTo(id) {
    const target = document.getElementById(id);
    target?.scrollIntoView();
    return target !== null;
}

// ---- код ----

async function colorCode(current) {
    const blocks = [...page.querySelectorAll("pre > code[class*=language-]")]
        .map((element) => ({ element, language: /language-(\S+)/.exec(element.className)[1].toLowerCase() }))
        .filter(({ language }) => language !== "mermaid");

    const misl = blocks.filter(({ language }) => MISL.includes(language));
    if (misl.length && mislScope) colorMisl(misl, current).catch((error) => console.warn("MiSL:", error));

    const others = blocks.filter(({ language }) => !MISL.includes(language));
    if (!others.length) return;
    await load("highlight.min.js");
    await Promise.all(LANGUAGES.map((name) => load(`languages/${name}.min.js`)));
    hljs.registerAliases(["hlsl"], { languageName: "cpp" });
    if (current !== version) return;
    for (const { element, language } of others) {
        if (hljs.getLanguage(language)) element.innerHTML = hljs.highlight(element.textContent, { language, ignoreIllegals: true }).value;
    }
}

// Имена областей грамматики TextMate и классы highlight.js. Подходит первая строка, с которой имя начинается.
const SCOPES = [
    ["comment", "comment"], ["string", "string"], ["constant.character", "string"], ["constant", "number"],
    ["keyword.control.directive", "meta"], ["keyword.operator", ""], ["keyword", "keyword"], ["storage", "keyword"],
    ["variable.language", "keyword"], ["entity.name.function", "title"], ["entity.name.type", "type"],
    ["entity.other.attribute-name", "meta"], ["punctuation.definition.attribute", "meta"],
];

// Виды имён из протокола языковых серверов.
const KINDS = {
    class: "type", struct: "type", interface: "type", enum: "type", typeParameter: "type",
    function: "title", method: "title", property: "property", enumMember: "number", decorator: "meta",
};

let grammar = null;

function loadGrammar() {
    grammar ??= (async () => {
        await Promise.all([load("textmate.js"), load("oniguruma.js")]);
        await onig.loadWASM(await (await fetch("/assets/lib/onig.wasm")).arrayBuffer());
        const registry = new vscodetextmate.Registry({
            onigLib: Promise.resolve({
                createOnigScanner: (patterns) => new onig.OnigScanner(patterns),
                createOnigString: (text) => new onig.OnigString(text),
            }),
            loadGrammar: async (scope) => {
                // Грамматика может звать чужие, например HLSL. Их может не быть, тогда этот код останется без цветов.
                const answer = await fetch(`/misl/${encodeURIComponent(scope)}`);
                return answer.ok ? vscodetextmate.parseRawGrammar(await answer.text(), "grammar.json") : null;
            },
        });
        return registry.loadGrammar(mislScope);
    })();
    grammar.catch(() => { grammar = null; });
    return grammar;
}

function classOf(scopes) {
    for (let i = scopes.length - 1; i >= 0; i--) {
        const found = SCOPES.find(([start]) => scopes[i] === start || scopes[i].startsWith(start + "."));
        if (found) return found[1];
    }
    return "";
}

async function colorMisl(blocks, current) {
    const rules = await loadGrammar();
    if (!rules || current !== version) return;
    blocks.forEach(({ element, language }, index) => {
        const code = element.textContent;
        const colors = new Array(code.length).fill("");
        let start = 0;
        let state = vscodetextmate.INITIAL;
        for (const line of code.split("\n")) {
            const result = rules.tokenizeLine(line, state);
            for (const token of result.tokens) colors.fill(classOf(token.scopes), start + token.startIndex, start + Math.min(token.endIndex, line.length));
            state = result.ruleStack;
            start += line.length + 1;
        }
        paint(element, code, colors);

        const key = `${current}:${index}`;
        waitingNames.set(key, (names) => {
            for (const { from, to, kind } of names) colors.fill(KINDS[kind] ?? "", from, to);
            paint(element, code, colors);
        });
        host.postMessage({ type: "misl", key, language, code });
    });
}

function paint(element, code, colors) {
    const pieces = [];
    for (let from = 0, to; from < code.length; from = to) {
        for (to = from + 1; to < code.length && colors[to] === colors[from]; to++);
        const text = document.createTextNode(code.slice(from, to));
        if (!colors[from]) { pieces.push(text); continue; }
        const span = document.createElement("span");
        span.className = `hljs-${colors[from]}`;
        span.append(text);
        pieces.push(span);
    }
    element.replaceChildren(...pieces);
}

// ---- схемы ----

async function drawDiagrams(current) {
    const sources = [...page.querySelectorAll("pre > code.language-mermaid")];
    if (!sources.length) return;
    await load("mermaid.min.js");
    mermaid.initialize({
        startOnLoad: false, securityLevel: "strict", theme: dark.matches ? "dark" : "default",
        fontFamily: "Segoe UI, sans-serif", suppressErrorRendering: true,
    });
    for (const [index, code] of sources.entries()) {
        const source = code.textContent;
        const key = `${dark.matches}\n${source}`;
        let error = null;
        if (!diagrams.has(key)) {
            try {
                diagrams.set(key, (await mermaid.render(`diagram-${current}-${index}`, source)).svg);
            } catch (problem) {
                error = problem;
            }
        }
        if (current !== version) return;
        const box = document.createElement("div");
        if (error) {
            box.className = "diagram-error";
            box.textContent = `Mermaid: ${error.message}`;
            code.parentElement.after(box);
        } else {
            box.className = "diagram";
            box.innerHTML = diagrams.get(key);
            box.dataset.source = source;
            code.parentElement.replaceWith(box);
        }
    }
}

// Цвета схемы вписаны в неё саму, поэтому с новой темой её надо рисовать заново.
dark.addEventListener("change", () => {
    for (const box of page.querySelectorAll(".diagram")) {
        const pre = document.createElement("pre");
        const code = document.createElement("code");
        code.className = "language-mermaid";
        code.textContent = box.dataset.source;
        pre.append(code);
        box.replaceWith(pre);
    }
    drawDiagrams(version);
});

// ---- ссылки, клавиши, прокрутка ----

function follow(event) {
    const link = event.target.closest?.("a");
    if (!link) return;
    event.preventDefault();
    const address = link.getAttribute("href") ?? link.getAttribute("xlink:href");
    if (event.button > 1 || !address) return;
    host.postMessage({ type: "link", address, newTab: event.button === 1 || event.ctrlKey });
}

document.addEventListener("click", follow);
document.addEventListener("auxclick", follow);
document.addEventListener("mousedown", (event) => {
    // Иначе средняя кнопка на ссылке включила бы прокрутку.
    if (event.button === 1 && event.target.closest?.("a")) event.preventDefault();
});
document.addEventListener("dragstart", (event) => event.preventDefault());

for (const name of ["mousedown", "mouseup"]) {
    document.addEventListener(name, (event) => {
        if (event.button !== 3 && event.button !== 4) return;
        event.preventDefault();
        if (name === "mouseup") host.postMessage({ type: "key", name: event.button === 3 ? "back" : "forward" });
    });
}

function keyOf(event) {
    if (event.altKey && !event.ctrlKey) return { ArrowLeft: "back", ArrowRight: "forward" }[event.code];
    if (!event.ctrlKey || event.altKey) return undefined;
    if (event.code === "Tab") return event.shiftKey ? "previous" : "next";
    return event.shiftKey ? undefined : { KeyW: "close", F4: "close", KeyO: "open", KeyT: "open" }[event.code];
}

document.addEventListener("keydown", (event) => {
    const name = event.code === "F5" ? "reload" : keyOf(event);
    if (!name) return;
    event.preventDefault();
    host.postMessage({ type: "key", name });
});

for (const name of ["wheel", "keydown", "pointerdown"]) addEventListener(name, () => { userScrolled = true; }, { passive: true });

function reportHeading() {
    let current = null;
    for (const one of headings) {
        if (one.getBoundingClientRect().top > 80) break;
        current = one;
    }
    // Последние разделы бывают короче окна и до верха не доезжают.
    if (scrollY > 0 && scrollY + innerHeight >= document.documentElement.scrollHeight - 2) current = headings.at(-1) ?? null;
    const id = (current ?? headings[0])?.id ?? "";
    if (id === heading) return;
    heading = id;
    host.postMessage({ type: "heading", id });
}

let planned = false;
addEventListener("scroll", () => {
    if (planned) return;
    planned = true;
    requestAnimationFrame(() => {
        planned = false;
        host.postMessage({ type: "scroll", top: scrollY });
        reportHeading();
    });
}, { passive: true });

host.addEventListener("message", ({ data }) => {
    if (data.type === "show") {
        heading = null;
        show(data);
    } else if (data.type === "place") {
        userScrolled = true;
        place(data);
    } else if (data.type === "names") {
        waitingNames.get(data.key)?.(data.names);
        waitingNames.delete(data.key);
    }
});

host.postMessage({ type: "ready" });
