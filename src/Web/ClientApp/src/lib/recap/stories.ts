import type {RecapPeopleGraph} from "$lib/api/recap";

// Only the screens present for this member get a progress segment.
export function stories(root: HTMLElement) {
    const bar = document.createElement("div");
    bar.className = "mc-bands";
    bar.setAttribute("aria-hidden", "true");
    root.prepend(bar);
    let screens: HTMLElement[] = [];
    let active = -1;
    function update() {
        const middle = root.getBoundingClientRect().top + root.clientHeight * 0.45;
        const index = screens.findIndex(el => el.getBoundingClientRect().bottom > middle);
        if (index === active || index < 0) return;
        active = index;
        screens.forEach((screen, i) => {
            screen.classList.toggle("mc-on", i === index);
            bar.children[i].classList.toggle("done", i <= index);
        });
    }
    function refresh() {
        screens = Array.from(root.querySelectorAll(".mc-art")).map(el => el.parentElement!);
        const club = root.querySelector<HTMLElement>(".mc-club");
        if (club) screens.push(club);
        active = -1;
        bar.replaceChildren(...screens.map(() => document.createElement("i")));
        update();
    }
    const observer = new MutationObserver(refresh);
    const track = root.querySelector(".mc-track");
    if (track) observer.observe(track, {childList:true});
    const resize = new ResizeObserver(update);
    resize.observe(root);
    root.addEventListener("scroll", update, {passive:true});
    refresh();
    return {destroy() {
        observer.disconnect();
        resize.disconnect();
        root.removeEventListener("scroll", update);
        bar.remove();
    }};
}

type CircleOptions = {
    graph: RecapPeopleGraph;
    viewerId?: string;
    avatar?: (url: string | null, options: {w:number; h:number; fit:"cover"}) => string | undefined;
};

// Edges are undirected. Their weights are computed once on the server.
export function circle(host: HTMLElement, initial: CircleOptions) {
    let options = initial;
    const picker = document.createElement("select");
    picker.setAttribute("aria-label", "Музыкант в центре");
    const plot = document.createElement("div");
    plot.className = "mc-plot";
    const caption = document.createElement("p");
    caption.setAttribute("aria-live","polite");
    const toolbar = document.createElement("div");
    toolbar.className = "mc-tools";
    function button(label: string) {
        const el = document.createElement("button");
        el.type = "button";
        el.textContent = label;
        return el;
    }
    const back = button("← Назад");
    const home = button("К себе");
    const more = button("Ещё →");
    toolbar.append(back, home, more);
    const history: {id:string; page:number}[] = [];
    let people = new Map<string, RecapPeopleGraph["nodes"][number]>();
    let start = "";
    let page = 0;
    let rotation = 0;
    let drag: {x:number; y:number; angle:number; id:number} | undefined;
    let moved = false;
    // All coordinates are percentages of the square plot. Each spoke follows both endpoints.
    type Bubble = {
        el: HTMLElement; line?: HTMLElement; angle: number;
        dx: number; dy: number; release?: {x:number; y:number; time:number};
    };
    let bubbles: Bubble[] = [];
    let frame = 0;
    let held: {bubble:Bubble; pointer:number; x:number; y:number; dx:number; dy:number; size:number} | undefined;
    function resetPhysics() {
        if (frame) cancelAnimationFrame(frame);
        frame = 0;
        bubbles = [];
        held = undefined;
        drag = undefined;
        moved = false;
        rotation = 0;
    }
    function layout() {
        const origin = bubbles[0];
        if (!origin) return;
        const cx = 50 + origin.dx, cy = 50 + origin.dy;
        for (const b of bubbles) {
            const a = b.angle + rotation;
            const x = b.line ? 50 + 36*Math.cos(a) + b.dx : cx;
            const y = b.line ? 50 + 36*Math.sin(a) + b.dy : cy;
            b.el.style.left = x+"%";
            b.el.style.top = y+"%";
            if (!b.line) continue;
            b.line.style.left = cx+"%";
            b.line.style.top = cy+"%";
            b.line.style.width = Math.hypot(x-cx,y-cy)+"%";
            b.line.style.transform = "translateY(-50%) rotate("+Math.atan2(y-cy,x-cx)+"rad)";
        }
    }
    function settle(now:number) {
        frame = 0;
        let running = false;
        for (const b of bubbles) {
            const r = b.release;
            if (!r) continue;
            const t = Math.max(0,now-r.time)/1000;
            // Damped spring with zero initial velocity, independent of display refresh rate.
            const k = Math.exp(-9*t)*(Math.cos(7*t)+9/7*Math.sin(7*t));
            if (t >= .85) {
                b.dx = b.dy = 0;
                b.release = undefined;
            } else {
                b.dx = r.x*k;
                b.dy = r.y*k;
                running = true;
            }
        }
        layout();
        if (running) frame = requestAnimationFrame(settle);
    }
    function tether(el:HTMLElement, angle=0, line?:HTMLElement) {
        const b:Bubble = {el, angle, line, dx:0, dy:0};
        bubbles.push(b);
        el.onpointerdown = e => {
            e.stopPropagation();
            if (held || drag || !e.isPrimary || e.button !== 0) return;
            moved = false;
            b.release = undefined;
            held = {bubble:b, pointer:e.pointerId, x:e.clientX, y:e.clientY,
                dx:b.dx, dy:b.dy, size:Math.max(1,plot.clientWidth)};
            el.setPointerCapture(e.pointerId);
            el.classList.toggle("mc-held",true);
        };
        el.onpointermove = e => {
            if (!held || held.bubble !== b || e.pointerId !== held.pointer) return;
            const x = e.clientX-held.x, y = e.clientY-held.y;
            if (!moved && Math.hypot(x,y) < 5) return;
            moved = true;
            const dx = held.dx+100*x/held.size, dy = held.dy+100*y/held.size;
            const distance = Math.hypot(dx,dy);
            const gain = distance > 18 ? (18+14*Math.tanh((distance-18)/14))/distance : 1;
            const a = angle + rotation;
            const ax = line ? 36*Math.cos(a) : 0, ay = line ? 36*Math.sin(a) : 0;
            b.dx = Math.max(-42-ax,Math.min(42-ax,dx*gain));
            b.dy = Math.max(-41-ay,Math.min(41-ay,dy*gain));
            layout();
        };
        function release(e:PointerEvent) {
            if (!held || held.bubble !== b || held.pointer !== e.pointerId) return;
            held = undefined;
            el.classList.toggle("mc-held",false);
            if (!b.dx && !b.dy) return;
            if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
                b.dx = b.dy = 0;
                layout();
                return;
            }
            b.release = {x:b.dx,y:b.dy,time:performance.now()};
            if (!frame) frame = requestAnimationFrame(settle);
        }
        el.onpointerup = el.onpointercancel = el.onlostpointercapture = release;
    }

    function choose(id: string) {
        if (!people.has(id) || id === picker.value) return;
        history.push({id:picker.value, page});
        if (history.length > 100) history.shift();
        picker.value = id;
        page = 0;
        draw();
    }
    function display(n: RecapPeopleGraph["nodes"][number]) {
        return n.name.trim() || "Участник";
    }
    function portrait(n: RecapPeopleGraph["nodes"][number]) {
        const badge = document.createElement("span");
        badge.className = "mc-face";
        badge.textContent = display(n).split(/\s+/).slice(0,2).map(s => s[0]).join("").toUpperCase();
        badge.setAttribute("aria-hidden","true");
        if (n.avatarUrl && options.avatar) {
            const src = options.avatar(n.avatarUrl,{w:128,h:128,fit:"cover"});
            if (src) {
                const img = document.createElement("img");
                img.alt = "";
                img.onerror = () => img.remove();
                img.src = src;
                badge.append(img);
            }
        }
        return badge;
    }
    function draw() {
        const person = people.get(picker.value);
        if (!person) return;
        const list = options.graph.links.filter(e => (e.source === person.id || e.target === person.id)
            && e.source !== e.target && e.weight > 0 && people.has(e.source) && people.has(e.target))
            .sort((a,b) => b.weight - a.weight);
        const pages = Math.ceil(list.length / 6);
        picker.dataset.current = person.id;
        more.dataset.pages = String(pages);
        const group = list.slice(page*6,page*6+6);
        const summary = display(person)+" · песен за год: "+person.songs+
            (list.length ? " · связей: "+list.length : " · в графе нет связей");
        caption.textContent = summary;
        back.disabled = history.length === 0;
        home.disabled = picker.value === start;
        more.hidden = pages < 2;
        more.textContent = (page+1)+" / "+pages+" →";
        more.setAttribute("aria-label","Следующие связи, страница "+(page+1)+" из "+pages);
        plot.replaceChildren();
        const center = document.createElement("div");
        center.className = "mc-core";
        center.title = summary;
        const score = document.createElement("strong");
        score.textContent = String(person.songs);
        center.append(portrait(person),score);
        plot.append(center);
        resetPhysics();
        tether(center);
        group.forEach((e,i) => {
            const n = people.get(e.source === person.id ? e.target : e.source)!;
            const line = document.createElement("i");
            const node = button("");
            node.className = "mc-node";
            const label = document.createElement("span");
            label.className = "mc-name";
            label.textContent = display(n);
            const value = document.createElement("strong");
            value.textContent = String(e.weight);
            node.append(portrait(n), label, value);
            const description = display(person)+" × "+display(n)+" · общих песен: "+e.weight;
            node.title = description;
            node.setAttribute("aria-label", description);
            const strength = e.weight / list[0].weight;
            line.style.height = (1+3*strength)+"px";
            line.style.opacity = String(.42+.58*strength);
            line.style.setProperty("--speed", (3-strength*1.6)+"s");
            node.style.setProperty("--phase", (-i*.57)+"s");
            tether(node,2*Math.PI*i/group.length - Math.PI/2,line);
            function highlight(on: boolean) {
                line.classList.toggle("mc-lit",on);
                caption.textContent = on ? description : summary;
            }
            node.onpointerenter = event => {if (event.pointerType === "mouse") highlight(true);};
            node.onpointerleave = () => highlight(false);
            node.onfocus = () => highlight(true);
            node.onblur = () => highlight(false);
            node.onclick = event => {
                if (moved && event.detail) {moved = false; return;}
                choose(n.id);
                if (!event.detail) picker.focus({preventScroll:true});
            };
            plot.append(line,node);
        });
        layout();
    }
    plot.onpointerdown = e => {
        if (held || !e.isPrimary || e.button !== 0) return;
        moved = false;
        drag = {x:e.clientX,y:e.clientY,angle:rotation,id:e.pointerId};
    };
    plot.onpointermove = e => {
        if (!drag || drag.id !== e.pointerId) return;
        const dx = e.clientX-drag.x;
        if (!moved && (Math.abs(dx)<7 || Math.abs(dx)<Math.abs(e.clientY-drag.y))) return;
        if (!moved) plot.setPointerCapture(e.pointerId);
        moved = true;
        rotation = drag.angle + dx*2*Math.PI/Math.max(1,plot.clientWidth);
        layout();
    };
    plot.onpointerup = plot.onpointercancel = plot.onlostpointercapture = () => {drag=undefined;};
    plot.ondragstart = () => false;
    picker.onchange = () => {
        const next = picker.value;
        picker.value = picker.dataset.current ?? start;
        choose(next);
        picker.dataset.current = picker.value;
    };
    home.onclick = () => choose(start);
    back.onclick = () => {
        const prev = history.pop();
        if (!prev) return;
        picker.value = prev.id;
        page = prev.page;
        draw();
    };
    more.onclick = () => {
        const total = Number(more.dataset.pages);
        if (total > 1) {page = (page+1)%total; draw();}
    };
    function update(input: CircleOptions) {
        resetPhysics();
        options = input;
        history.length = 0;
        page = 0;
        const sorted = [...input.graph.nodes].sort((a,b) => b.songs-a.songs);
        people = new Map(sorted.map(n => [n.id,n]));
        picker.replaceChildren();
        if (!sorted.length) {
            host.textContent = "Пока нет участников";
            return;
        }
        const viewer = sorted.find(n => n.id.toLowerCase() === input.viewerId?.toLowerCase());
        start = (viewer ?? sorted[0]).id;
        home.textContent = viewer ? "К себе" : "В начало";
        for (const n of sorted) picker.add(new Option(display(n)+(n===viewer?" · это ты":""),n.id));
        picker.value = start;
        const hint = document.createElement("small");
        hint.textContent = "Потяни пузырёк и отпусти. Нажми на него, чтобы открыть связи. Цифры у соседних участников — общие песни.";
        host.replaceChildren(picker,plot,caption,toolbar,hint);
        draw();
    }
    update(initial);
    return {update,destroy(){resetPhysics();host.replaceChildren();}};
}
