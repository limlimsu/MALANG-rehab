/* MALANG Rehab 치료사 대시보드 — 외부 라이브러리 없이 동작 (부스에 인터넷이 없어도 됨) */
(() => {
  "use strict";

  const POLL_MS = 3000;
  const GRIP_LINE = 50;    // 1단계 쥐기 기준 (게임 치료사 화면과 같음)
  const RELEASE_LINE = 20; // 1단계 놓기 기준
  const STAGES = [
    { n: 1, name: "1단계 · 몬스터 격파", short: "1 몬스터", color: "var(--series-1)" },
    { n: 2, name: "2단계 · 파워 차징", short: "2 로켓", color: "var(--series-2)" },
    { n: 3, name: "3단계 · 리듬 타이밍", short: "3 리듬", color: "var(--series-3)" },
  ];
  const SVG = "http://www.w3.org/2000/svg";
  const DAY_NAMES = ["일", "월", "화", "수", "목", "금", "토"];

  const state = {
    data: null,
    child: null,
    known: null,       // 이미 본 실제 세션 id
    openId: null,
    online: false,
  };

  const $ = (id) => document.getElementById(id);
  const tooltip = $("tooltip");

  // ---------------- 형식 ----------------

  const isNum = (v) => typeof v === "number" && isFinite(v);
  const fmt = (v, d = 0) => (isNum(v) ? v.toFixed(d) : "—");
  const parseTime = (s) => new Date(s);
  const dateKey = (d) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
  const shortDate = (d) => `${d.getMonth() + 1}/${d.getDate()} (${DAY_NAMES[d.getDay()]})`;
  const hm = (d) => `${String(d.getHours()).padStart(2, "0")}:${String(d.getMinutes()).padStart(2, "0")}`;
  const longDate = (d) => `${d.getFullYear()}년 ${d.getMonth() + 1}월 ${d.getDate()}일 (${DAY_NAMES[d.getDay()]}) ${hm(d)}`;
  const duration = (sec) => (isNum(sec) ? `${Math.floor(sec / 60)}분 ${String(Math.round(sec % 60)).padStart(2, "0")}초` : "—");
  const mean = (xs) => { const v = xs.filter(isNum); return v.length ? v.reduce((a, b) => a + b, 0) / v.length : null; };
  const accuracy = (s) => mean([s.s2Mae, s.s3Mae]);
  const deviceName = (d) => ({ Ble: "말랑이 (BLE)", Udp: "USB 센서", Mock: "모의 입력" }[d] || d || "—");

  function el(tag, attrs, ...children) {
    const node = document.createElement(tag);
    if (attrs) for (const [k, v] of Object.entries(attrs)) {
      if (v === null || v === undefined || v === false) continue;
      if (k === "class") node.className = v;
      else if (k === "text") node.textContent = v;
      else if (k === "style") node.style.cssText = v;
      else node.setAttribute(k, v === true ? "" : v);
    }
    for (const c of children.flat()) if (c !== null && c !== undefined) node.append(c instanceof Node ? c : document.createTextNode(String(c)));
    return node;
  }

  function svg(tag, attrs, parent) {
    const node = document.createElementNS(SVG, tag);
    if (attrs) for (const [k, v] of Object.entries(attrs)) {
      if (k === "text") node.textContent = v; else node.setAttribute(k, v);
    }
    if (parent) parent.appendChild(node);
    return node;
  }

  // ---------------- 툴팁 ----------------

  function showTip(evt, lines) {
    tooltip.replaceChildren();
    lines.forEach((line, i) => {
      if (i > 0) tooltip.append(el("br"));
      tooltip.append(i === 0 ? el("strong", { text: line }) : document.createTextNode(line));
    });
    tooltip.hidden = false;
    const pad = 14;
    const r = tooltip.getBoundingClientRect();
    let x = evt.clientX + pad;
    let y = evt.clientY + pad;
    if (x + r.width > window.innerWidth - 8) x = evt.clientX - r.width - pad;
    if (y + r.height > window.innerHeight - 8) y = evt.clientY - r.height - pad;
    tooltip.style.left = `${x}px`;
    tooltip.style.top = `${y}px`;
  }
  const hideTip = () => { tooltip.hidden = true; };

  // ---------------- 데이터 ----------------

  async function poll() {
    try {
      const res = await fetch("/api/overview", { cache: "no-store" });
      if (!res.ok) throw new Error(res.status);
      const data = await res.json();
      setOnline(true);
      receive(data);
    } catch (e) {
      setOnline(false);
    } finally {
      setTimeout(poll, POLL_MS);
    }
  }

  function setOnline(on) {
    state.online = on;
    const live = $("live");
    live.classList.toggle("on", on);
    live.classList.toggle("off", !on);
    $("liveText").textContent = on ? "실시간 · 3초마다 갱신" : "서버 연결 끊김 — server.py 실행 확인";
  }

  function receive(data) {
    const realIds = data.sessions.filter((s) => !s.sample).map((s) => s.id);
    const firstLoad = state.known === null;
    const fresh = firstLoad ? [] : realIds.filter((id) => !state.known.has(id));
    state.known = new Set(realIds);

    const prevSig = state.data ? signature(state.data) : "";
    state.data = data;

    if (!state.child || !data.children.some((c) => c.code === state.child)) {
      state.child = pickDefaultChild(data);
    }

    if (fresh.length) {
      const newest = data.sessions.find((s) => s.id === fresh[fresh.length - 1]);
      toast(`새 세션 도착 · ${newest.childCode} · ${hm(parseTime(newest.startedAt))}`);
      state.child = newest.childCode;
      render(new Set(fresh));
      if (!state.openId) openSession(newest.id);
      return;
    }

    if (firstLoad || signature(data) !== prevSig) render();

    if (firstLoad) {
      const c = location.hash.match(/c=([\w-]+)/);
      if (c && data.children.some((x) => x.code === c[1])) { state.child = c[1]; render(); }
      const m = location.hash.match(/s=([\w-]+)/);
      if (m) openSession(m[1]);
    }
  }

  const signature = (d) => d.sessions.map((s) => s.id).join(",") + "|" + d.children.length;

  function pickDefaultChild(data) {
    const today = dateKey(new Date());
    const booth = data.children.find((c) => c.booth);
    if (booth && booth.lastAt && dateKey(parseTime(booth.lastAt)) === today) return booth.code;
    const sample = data.children.find((c) => c.sample);
    return (sample || booth || data.children[0] || {}).code || null;
  }

  // ---------------- 화면 ----------------

  function render(freshIds) {
    const data = state.data;
    renderChildList(data);
    const foot = [`세션 폴더: ${data.dataDir}\\sessions`];
    if (!data.sessionsDirExists) foot.push("(아직 없음 — 게임을 한 번 끝내면 생깁니다)");
    if (data.badFiles.length) foot.push(`읽지 못한 파일 ${data.badFiles.length}개`);
    $("sideFoot").textContent = foot.join(" ");

    const sessions = data.sessions.filter((s) => s.childCode === state.child);
    const empty = !sessions.length;
    $("emptyState").hidden = !empty;
    $("childView").hidden = empty;
    $("emptyPath").textContent = `세션 폴더: ${data.dataDir}\\sessions`;
    if (empty) return;

    const child = data.children.find((c) => c.code === state.child);
    renderHead(child);
    renderTiles(child, sessions);
    renderHeatmap(sessions);
    renderTrends(child, sessions);
    renderLog(sessions, freshIds || new Set());
  }

  function renderChildList(data) {
    const list = $("childList");
    list.replaceChildren();
    for (const c of data.children) {
      const last = c.lastAt ? parseTime(c.lastAt) : null;
      const badge = c.booth ? el("span", { class: "badge live-b", text: "실시간" }) : c.sample ? el("span", { class: "badge", text: "샘플" }) : null;
      const btn = el("button", { type: "button", "aria-current": c.code === state.child ? "true" : "false" },
        el("span", { class: "child-top" }, c.code, badge),
        el("span", { class: "child-sub", text: c.label || "" }),
        el("span", { class: "child-sub", text: `세션 ${c.sessions}회 · Lv ${c.level ?? "—"}${last ? " · 최근 " + shortDate(last) : ""}` }));
      btn.addEventListener("click", () => { state.child = c.code; render(); $("main").scrollTop = 0; });
      list.append(el("li", null, btn));
    }
  }

  function renderHead(child) {
    $("childCode").textContent = child.code;
    const badge = $("childBadge");
    badge.className = "badge" + (child.booth ? " live-b" : "");
    badge.textContent = child.booth ? "실시간 · 부스" : child.sample ? "샘플" : "실제 기록";
    $("childLabel").textContent = child.label || "";
    $("sampleNote").hidden = !child.sample;
  }

  function renderTiles(child, sessions) {
    const first = sessions[0];
    const last = sessions[sessions.length - 1];
    const now = new Date();
    const since = new Date(now); since.setDate(since.getDate() - 27); since.setHours(0, 0, 0, 0);
    const days = new Set(sessions.map((s) => parseTime(s.startedAt)).filter((d) => d >= since).map(dateKey));
    const todayCount = sessions.filter((s) => dateKey(parseTime(s.startedAt)) === dateKey(now)).length;

    // 부스 체험자는 매번 다른 사람 → "처음 대비" 대신 부스 평균과 비교
    const compare = (get, unit, d) => {
      const v = get(last);
      if (!isNum(v)) return { text: "기록 없음", cls: "" };
      if (child.booth) {
        const avg = mean(sessions.map(get));
        return { text: `부스 평균 ${fmt(avg, d)}${unit}`, cls: "" };
      }
      const base = get(first);
      if (sessions.length < 2 || !isNum(base)) return { text: "첫 세션", cls: "" };
      const diff = v - base;
      const better = diff < 0; // 오차·흔들림·시간은 낮을수록 좋다
      if (Math.abs(diff) < Math.pow(10, -d) / 2) return { text: "첫 세션과 같음", cls: "" };
      return { text: `첫 세션 대비 ${diff > 0 ? "+" : "−"}${fmt(Math.abs(diff), d)}${unit} ${better ? "▼ 좋아짐" : "▲ 나빠짐"}`, cls: better ? "good" : "bad" };
    };

    const acc = compare(accuracy, "%p", 1);
    const hold = compare((s) => s.s2HoldSd, "%p", 1);
    const react = compare((s) => s.s1ReactionMs, " ms", 0);

    const tiles = [
      { label: "총 세션", value: sessions.length, unit: "회", delta: child.booth ? `오늘 체험 ${todayCount}회` : `${shortDate(parseTime(first.startedAt))}부터` },
      { label: "최근 4주 참여일", value: days.size, unit: "일 / 28", delta: `주 평균 ${fmt(sessions.filter((s) => parseTime(s.startedAt) >= since).length / 4, 1)}회` },
      { label: "힘 정확도 오차 (최근)", value: fmt(accuracy(last), 1), unit: "%p", delta: acc.text, cls: acc.cls },
      { label: "유지 안정성 SD (최근)", value: fmt(last.s2HoldSd, 1), unit: "%p", delta: hold.text, cls: hold.cls },
      { label: "반응 시간 (최근)", value: fmt(last.s1ReactionMs, 0), unit: "ms", delta: react.text, cls: react.cls },
    ];
    $("tiles").replaceChildren(...tiles.map((t) => el("div", { class: "tile" },
      el("div", { class: "tile-label", text: t.label }),
      el("div", { class: "tile-value" }, String(t.value), el("small", { text: t.unit })),
      el("div", { class: "tile-delta" + (t.cls ? " " + t.cls : ""), text: t.delta }))));
  }

  function renderHeatmap(sessions) {
    const WEEKS = 14;
    const counts = new Map();
    for (const s of sessions) {
      const k = dateKey(parseTime(s.startedAt));
      counts.set(k, (counts.get(k) || 0) + 1);
    }
    const today = new Date(); today.setHours(0, 0, 0, 0);
    const monday = new Date(today); monday.setDate(today.getDate() - ((today.getDay() + 6) % 7));
    const start = new Date(monday); start.setDate(monday.getDate() - (WEEKS - 1) * 7);

    const days = el("div", { class: "heat-days" }, el("span"), ...["월", "", "수", "", "금", "", ""].map((t) => el("span", { text: t })));
    const grid = el("div", { class: "heat-grid", role: "img", "aria-label": "최근 14주 참여 기록" });
    let lastMonth = -1;
    let activeDays = 0;
    for (let w = 0; w < WEEKS; w++) {
      const weekStart = new Date(start); weekStart.setDate(start.getDate() + w * 7);
      const m = weekStart.getMonth();
      grid.append(el("span", { class: "heat-month", text: m !== lastMonth ? `${m + 1}월` : "" }));
      lastMonth = m;
      for (let d = 0; d < 7; d++) {
        const day = new Date(weekStart); day.setDate(weekStart.getDate() + d);
        const n = counts.get(dateKey(day)) || 0;
        if (n) activeDays++;
        const future = day > today;
        const cell = el("span", {
          class: "heat-cell" + (future ? " future" : "") + (+day === +today ? " today" : ""),
          "data-n": String(Math.min(n, 3)),
        });
        if (!future) {
          const label = `${day.getMonth() + 1}월 ${day.getDate()}일 (${DAY_NAMES[day.getDay()]})`;
          cell.addEventListener("pointermove", (e) => showTip(e, [n ? `세션 ${n}회` : "쉬는 날", label]));
          cell.addEventListener("pointerleave", hideTip);
        }
        grid.append(cell);
      }
    }
    const legend = el("div", { class: "heat-legend" }, "적음",
      ...[0, 1, 2, 3].map((n) => el("span", { class: "heat-cell", "data-n": String(n) })), "많음 (3회+)");
    $("heatmap").replaceChildren(days, grid, legend);
    $("heatCaption").textContent = `최근 14주 중 ${activeDays}일 참여 · 오늘은 테두리`;
  }

  const TRENDS = [
    { title: "힘 정확도 오차", sub: "2·3단계 목표와의 평균 차이 · 낮을수록 좋음", get: accuracy, unit: "%p", d: 1 },
    { title: "유지 안정성 (SD)", sub: "2단계 버티는 동안 흔들림 · 낮을수록 좋음", get: (s) => s.s2HoldSd, unit: "%p", d: 1 },
    { title: "반응 시간", sub: "1단계 몬스터 등장 → 쥐기 · 낮을수록 좋음", get: (s) => s.s1ReactionMs, unit: "ms", d: 0 },
    { title: "리듬 타이밍 오차", sub: "3단계 '지금!' 신호 대비 · 낮을수록 좋음", get: (s) => s.s3TimingMs, unit: "ms", d: 0 },
    { title: "2단계 목표 구간 폭", sub: "적응형 난이도 · 좁을수록 어려운 과제", get: (s) => s.s2Width, unit: "%p", d: 0, step: true },
    { title: "3단계 판정 창", sub: "적응형 난이도 · 짧을수록 어려운 과제", get: (s) => s.s3WindowMs, unit: "ms", d: 0, step: true },
  ];

  function renderTrends(child, sessions) {
    const box = $("trends");
    box.replaceChildren();
    for (const t of TRENDS) {
      const holder = el("div", { class: "trend" }, el("h3", { text: t.title }), el("div", { class: "trend-sub", text: t.sub }));
      box.append(holder);
      const pts = sessions.map((s, i) => ({ i, y: t.get(s), s })).filter((p) => isNum(p.y));
      lineChart(holder, pts, sessions.length, t);
    }
    $("trendNote").textContent = child.booth
      ? "부스 체험자는 매번 다른 사람입니다. 회차 추이보다 체험자 사이의 범위로 보세요. 장기 추이는 샘플 아동에서 볼 수 있습니다."
      : "가로축은 회차입니다 (날짜 간격과 무관). 난이도는 최근 성공률 80% 이상이면 한 단계 어렵게, 50% 미만이면 쉽게 자동 조정됩니다.";
  }

  function niceMax(v) {
    if (!(v > 0)) return 1;
    const p = Math.pow(10, Math.floor(Math.log10(v)));
    for (const m of [1, 1.2, 1.6, 2, 3, 4, 5, 6, 8, 10]) if (m * p >= v) return m * p;
    return 10 * p;
  }

  function lineChart(holder, pts, total, opt) {
    const W = Math.max(240, holder.clientWidth || 300);
    const H = 150;
    const M = { l: 38, r: 46, t: 10, b: 22 };
    const root = svg("svg", { viewBox: `0 0 ${W} ${H}`, role: "img", "aria-label": `${opt.title} 회차별 변화` });
    holder.append(root);

    if (!pts.length) {
      svg("text", { x: W / 2, y: H / 2, "text-anchor": "middle", class: "no-data", text: "이 지표 기록 없음" }, root);
      return;
    }

    const ymax = niceMax(Math.max(...pts.map((p) => p.y)) * 1.1);
    const xs = (i) => M.l + (total <= 1 ? (W - M.l - M.r) / 2 : (i / (total - 1)) * (W - M.l - M.r));
    const ys = (v) => H - M.b - (v / ymax) * (H - M.t - M.b);

    for (const f of [0, 0.5, 1]) {
      const v = ymax * f;
      svg("line", { x1: M.l, x2: W - M.r, y1: ys(v), y2: ys(v), class: f === 0 ? "baseline" : "gridline" }, root);
      svg("text", { x: M.l - 6, y: ys(v) + 3, "text-anchor": "end", class: "axis-text", text: fmt(v, v < 10 && v % 1 ? 1 : 0) }, root);
    }
    svg("text", { x: M.l, y: H - 6, class: "axis-text", text: "1회차" }, root);
    if (total > 1) svg("text", { x: W - M.r, y: H - 6, "text-anchor": "end", class: "axis-text", text: `${total}회차` }, root);

    let d = "";
    pts.forEach((p, k) => {
      const x = xs(p.i), y = ys(p.y);
      if (k === 0) d += `M${x},${y}`;
      else d += opt.step ? `H${x}V${y}` : `L${x},${y}`;
    });
    svg("path", { d, class: "series-line" }, root);
    if (pts.length <= 30) for (const p of pts) svg("circle", { cx: xs(p.i), cy: ys(p.y), r: 4, class: "series-dot" }, root);

    const lastP = pts[pts.length - 1];
    svg("text", { x: xs(lastP.i) + 8, y: ys(lastP.y) + 4, class: "end-label", text: fmt(lastP.y, opt.d) }, root);

    // 크로스헤어 + 툴팁
    const cross = svg("line", { y1: M.t, y2: H - M.b, class: "crosshair", visibility: "hidden" }, root);
    const hot = svg("circle", { r: 5, class: "series-dot", visibility: "hidden" }, root);
    const hit = svg("rect", { x: M.l - 10, y: 0, width: W - M.l - M.r + 20, height: H, fill: "transparent" }, root);
    hit.addEventListener("pointermove", (e) => {
      const box = root.getBoundingClientRect();
      const px = ((e.clientX - box.left) / box.width) * W;
      let best = pts[0];
      for (const p of pts) if (Math.abs(xs(p.i) - px) < Math.abs(xs(best.i) - px)) best = p;
      cross.setAttribute("x1", xs(best.i)); cross.setAttribute("x2", xs(best.i));
      cross.setAttribute("visibility", "visible");
      hot.setAttribute("cx", xs(best.i)); hot.setAttribute("cy", ys(best.y));
      hot.setAttribute("visibility", "visible");
      const when = parseTime(best.s.startedAt);
      showTip(e, [`${fmt(best.y, opt.d)} ${opt.unit}`, `${best.i + 1}회차 · ${shortDate(when)} ${hm(when)}`]);
    });
    hit.addEventListener("pointerleave", () => { cross.setAttribute("visibility", "hidden"); hot.setAttribute("visibility", "hidden"); hideTip(); });
  }

  function diffText(played, next, unit) {
    if (!isNum(next)) return "—";
    if (!isNum(played) || Math.abs(next - played) < 0.01) return `${fmt(next)}${unit} 유지`;
    return `${fmt(next)}${unit} ${next < played ? "▼ 어렵게" : "▲ 쉽게"}`;
  }

  function renderLog(sessions, freshIds) {
    const body = $("logTable").tBodies[0];
    body.replaceChildren();
    for (const s of [...sessions].reverse()) {
      const when = parseTime(s.startedAt);
      const s3 = isNum(s.s3Rate) ? `${Math.round(s.s3Rate * 100)}%` : "—";
      const rec = el("td");
      if (s.newRecord) rec.append(el("span", { class: "badge new", text: "★ 신기록" }), " ");
      if (isNum(s.levelAfter) && isNum(s.levelBefore) && s.levelAfter > s.levelBefore) rec.append(el("span", { class: "badge", text: `Lv ${s.levelBefore}→${s.levelAfter}` }));
      const row = el("tr", { tabindex: "0", class: freshIds.has(s.id) ? "fresh" : null },
        el("td", { text: `${shortDate(when)} ${hm(when)}` }),
        el("td", { text: s.shortCourse ? "시연" : "전체" }),
        el("td", { class: "num", text: String(s.totalScore) }),
        el("td", { class: "num", text: isNum(s.s1Reps) ? `${s.s1Reps}회` : "—" }),
        el("td", { class: "num", text: isNum(s.s1ReactionMs) ? `${fmt(s.s1ReactionMs)} ms` : "—" }),
        el("td", { class: "num", text: isNum(accuracy(s)) ? `오차 ${fmt(accuracy(s), 1)}%p` : "—" }),
        el("td", { class: "num", text: s3 }),
        el("td", { text: `2단계 ${diffText(s.s2Width, s.s2WidthNext, "%p")} · 3단계 ${diffText(s.s3WindowMs, s.s3WindowNext, "ms")}` }),
        rec);
      row.addEventListener("click", () => openSession(s.id));
      row.addEventListener("keydown", (e) => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); openSession(s.id); } });
      body.append(row);
    }
  }

  // ---------------- 세션 상세 ----------------

  async function openSession(id) {
    state.openId = id;
    let rec;
    try {
      const res = await fetch(`/api/session?id=${encodeURIComponent(id)}`, { cache: "no-store" });
      if (!res.ok) throw new Error(res.status);
      rec = await res.json();
    } catch (e) {
      state.openId = null;
      toast("세션을 열 수 없습니다");
      return;
    }
    if (state.openId !== id) return;

    if (rec.childCode && rec.childCode !== state.child && state.data) { state.child = rec.childCode; render(); }
    history.replaceState(null, "", `#s=${id}`);

    const s = rec.summary;
    const when = parseTime(s.startedAt);
    $("mTitle").textContent = longDate(when);
    $("mMeta").textContent = [rec.childCode, `Lv ${rec.levelBefore}${rec.levelAfter !== rec.levelBefore ? " → " + rec.levelAfter : ""}`,
      rec.shortCourse ? "시연 코스" : "전체 코스", duration(s.durationSec), deviceName(rec.device), `점수 ${rec.totalScore}`].join(" · ");
    $("mSample").hidden = !rec.sample;

    $("mLegend").replaceChildren(
      ...STAGES.map((st) => el("span", null, el("i", { style: `background:color-mix(in srgb, ${st.color} 35%, transparent)` }), st.short)),
      el("span", null, el("i", { class: "line", style: "background:var(--good-ink)" }), `쥐기 기준 ${GRIP_LINE}%`),
      el("span", null, el("i", { class: "line", style: "background:var(--series-1)" }), `놓기 기준 ${RELEASE_LINE}%`));

    const modal = $("modal");
    modal.hidden = false;
    renderCurve(rec);
    renderStageCards(rec);
    renderFoot(rec);
    modal.querySelector(".close").focus();
  }

  function closeModal() {
    $("modal").hidden = true;
    state.openId = null;
    hideTip();
    history.replaceState(null, "", location.pathname);
  }

  function renderCurve(rec) {
    const box = $("mCurve");
    box.replaceChildren();
    const T = rec.traceT || [], G = rec.traceG || [], S = rec.traceStage || [];
    const W = Math.max(400, box.clientWidth || 900), H = 260;
    const M = { l: 40, r: 12, t: 22, b: 26 };
    const root = svg("svg", { viewBox: `0 0 ${W} ${H}`, role: "img", "aria-label": "세션 힘 곡선" });
    box.append(root);
    if (!T.length) {
      svg("text", { x: W / 2, y: H / 2, "text-anchor": "middle", class: "no-data", text: "힘 기록 없음" }, root);
      return;
    }
    const t0 = T[0], t1 = T[T.length - 1] || 1;
    const xs = (t) => M.l + ((t - t0) / Math.max(0.001, t1 - t0)) * (W - M.l - M.r);
    const ys = (g) => H - M.b - (g / 100) * (H - M.t - M.b);

    // 단계 구간
    let segStart = 0;
    for (let i = 1; i <= S.length; i++) {
      if (i === S.length || S[i] !== S[segStart]) {
        const st = STAGES.find((x) => x.n === S[segStart]);
        if (st) {
          const x1 = xs(T[segStart]), x2 = xs(T[i - 1]);
          svg("rect", { x: x1, y: M.t, width: Math.max(1, x2 - x1), height: H - M.t - M.b, fill: st.color, "fill-opacity": 0.1 }, root);
          svg("text", { x: x1 + 6, y: M.t - 7, class: "band-label", text: st.short }, root);
        }
        segStart = i;
      }
    }
    for (const v of [0, 25, 50, 75, 100]) {
      svg("line", { x1: M.l, x2: W - M.r, y1: ys(v), y2: ys(v), class: v === 0 ? "baseline" : "gridline" }, root);
      svg("text", { x: M.l - 6, y: ys(v) + 3, "text-anchor": "end", class: "axis-text", text: `${v}` }, root);
    }
    svg("line", { x1: M.l, x2: W - M.r, y1: ys(GRIP_LINE), y2: ys(GRIP_LINE), class: "thresh", stroke: "var(--good-ink)", "stroke-opacity": 0.7 }, root);
    svg("line", { x1: M.l, x2: W - M.r, y1: ys(RELEASE_LINE), y2: ys(RELEASE_LINE), class: "thresh", stroke: "var(--series-1)", "stroke-opacity": 0.7 }, root);
    const span = t1 - t0;
    const stepS = span > 240 ? 60 : span > 90 ? 30 : 10;
    for (let t = 0; t <= span + 0.01; t += stepS) {
      svg("text", { x: xs(t0 + t), y: H - 8, "text-anchor": "middle", class: "axis-text", text: t >= 60 ? `${Math.floor(t / 60)}:${String(Math.round(t % 60)).padStart(2, "0")}` : `${Math.round(t)}초` }, root);
    }

    let d = "";
    for (let i = 0; i < T.length; i++) d += `${i ? "L" : "M"}${xs(T[i]).toFixed(1)},${ys(G[i]).toFixed(1)}`;
    svg("path", { d, fill: "none", stroke: "var(--ink)", "stroke-width": 1.6, "stroke-linejoin": "round" }, root);

    const cross = svg("line", { y1: M.t, y2: H - M.b, class: "crosshair", visibility: "hidden" }, root);
    const hot = svg("circle", { r: 4.5, fill: "var(--ink)", stroke: "var(--surface)", "stroke-width": 2, visibility: "hidden" }, root);
    const hit = svg("rect", { x: M.l, y: 0, width: W - M.l - M.r, height: H, fill: "transparent" }, root);
    hit.addEventListener("pointermove", (e) => {
      const r = root.getBoundingClientRect();
      const t = t0 + (((e.clientX - r.left) / r.width) * W - M.l) / (W - M.l - M.r) * (t1 - t0);
      let lo = 0, hi = T.length - 1;
      while (hi - lo > 1) { const mid = (lo + hi) >> 1; if (T[mid] < t) lo = mid; else hi = mid; }
      const i = Math.abs(T[lo] - t) < Math.abs(T[hi] - t) ? lo : hi;
      cross.setAttribute("x1", xs(T[i])); cross.setAttribute("x2", xs(T[i])); cross.setAttribute("visibility", "visible");
      hot.setAttribute("cx", xs(T[i])); hot.setAttribute("cy", ys(G[i])); hot.setAttribute("visibility", "visible");
      const st = STAGES.find((x) => x.n === S[i]);
      showTip(e, [`${fmt(G[i], 0)}%`, `${fmt(T[i] - t0, 1)}초 · ${st ? st.name : ""}`]);
    });
    hit.addEventListener("pointerleave", () => { cross.setAttribute("visibility", "hidden"); hot.setAttribute("visibility", "hidden"); hideTip(); });
  }

  function renderStageCards(rec) {
    const byN = new Map((rec.stages || []).map((s) => [s.stage, s]));
    const v = (x) => (isNum(x) && x !== -1 ? x : null);
    const rows = {
      1: (s) => [["반복 (쥐기–놓기)", `${s.repetitions}회`], ["몬스터 격파", `${s.score}마리`], ["평균 반응 시간", v(s.reactionMsMean) !== null ? `${fmt(s.reactionMsMean)} ms` : "—"]],
      2: (s) => [["로켓 발사", `${s.successes} / ${s.tries}`], ["목표 구간 폭", v(s.bandWidth) !== null ? `${fmt(s.bandWidth)}%p` : "—"], ["힘 정확도 오차", v(s.accuracyMae) !== null ? `${fmt(s.accuracyMae, 1)}%p` : "—"], ["유지 안정성 SD", v(s.holdSd) !== null ? `${fmt(s.holdSd, 1)}%p` : "—"]],
      3: (s) => [["리듬 성공", `${s.successes} / ${s.tries}`], ["판정 창", v(s.windowMs) !== null ? `${fmt(s.windowMs)} ms` : "—"], ["세기 오차", v(s.accuracyMae) !== null ? `${fmt(s.accuracyMae, 1)}%p` : "—"], ["타이밍 오차", v(s.timingErrMs) !== null ? `${fmt(s.timingErrMs)} ms` : "—"]],
    };
    $("mStages").replaceChildren(...STAGES.map((st) => {
      const s = byN.get(st.n);
      const card = el("div", { class: "stage-card", style: `--c:${st.color}` }, el("h4", { text: st.name }));
      if (!s) { card.append(el("p", { class: "muted", text: "하지 않음" })); return card; }
      const dl = el("dl");
      for (const [k, val] of rows[st.n](s)) dl.append(el("dt", { text: k }), el("dd", { text: val }));
      card.append(dl);
      if (s.outcomes && s.outcomes.length) {
        card.append(el("div", { class: "outcomes", "aria-label": "시행별 결과" },
          ...s.outcomes.map((o, i) => el("span", { class: o ? "ok" : "", title: `${i + 1}번째 ${o ? "성공" : "실패"}`, text: o ? "✓" : "✕" }))));
      }
      return card;
    }));
  }

  function renderFoot(rec) {
    const s = rec.summary;
    const cal = !rec.calibrated ? "보정 없음" : rec.device === "Mock" ? "모의 입력 — 0–100% 그대로" : `휴식 ${fmt(rec.calRest)} · 최대 ${fmt(rec.calMax)} (원시값 합)`;
    $("mFoot").replaceChildren(
      el("div", null, el("b", { text: "개인 보정" }), cal),
      el("div", null, el("b", { text: "다음 세션 난이도" }), `2단계 ${diffText(s.s2Width, s.s2WidthNext, "%p")} · 3단계 ${diffText(s.s3WindowMs, s.s3WindowNext, "ms")}`),
      el("div", null, el("b", { text: rec.sample ? "데이터" : "저장 파일" }), rec.sample ? "샘플 (가상 아동, 저장 안 됨)" : `sessions\\${rec.id}.json · 힘 기록 ${(rec.traceT || []).length}개 (${rec.traceHz} Hz)`));
  }

  // ---------------- 기타 ----------------

  let toastTimer = 0;
  function toast(text) {
    const t = $("toast");
    t.textContent = text;
    t.hidden = false;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { t.hidden = true; }, 4000);
  }

  document.addEventListener("click", (e) => { if (e.target.closest("[data-close]")) closeModal(); });
  document.addEventListener("keydown", (e) => { if (e.key === "Escape" && !$("modal").hidden) closeModal(); });

  let resizeTimer = 0;
  window.addEventListener("resize", () => {
    clearTimeout(resizeTimer);
    resizeTimer = setTimeout(() => {
      if (state.data) render();
      if (state.openId && !$("modal").hidden) openSession(state.openId);
    }, 200);
  });

  poll();
})();
