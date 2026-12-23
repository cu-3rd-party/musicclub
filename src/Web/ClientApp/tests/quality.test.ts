import assert from "node:assert/strict";
import { test } from "node:test";

import { applyPlan, chooseLevel, planFor, type GraphData } from "../src/lib/recap/quality.ts";

function node(id: string, songs: number): GraphData["nodes"][number] {
    return { id, name: id.toUpperCase(), avatarUrl: null, songs };
}

function data(nodes: GraphData["nodes"], links: GraphData["links"]): GraphData {
    return { nodes, links };
}

test("план каждого уровня упрощает только то, что заявлено", () => {
    assert.deepEqual(planFor(0), { level: 0, minWeight: 1, maxNodes: 120, textureSize: 64, links: true });
    assert.deepEqual(planFor(1), { level: 1, minWeight: 2, maxNodes: 120, textureSize: 64, links: true });
    assert.deepEqual(planFor(2), { level: 2, minWeight: 2, maxNodes: 60, textureSize: 64, links: true });
    assert.deepEqual(planFor(3), { level: 3, minWeight: 2, maxNodes: 60, textureSize: 32, links: false });
});

test("уровень 3 оставляет только людей, без связей", () => {
    const input = data(
        [node("a", 5), node("b", 4)],
        [{ source: "a", target: "b", weight: 9 }],
    );

    const result = applyPlan(planFor(3), input);

    assert.equal(result.nodes.length, 2);
    assert.deepEqual(result.links, []);
});

test("уровень 1 отбрасывает связи в одну общую песню, узлы не трогает", () => {
    const input = data(
        [node("a", 5), node("b", 4), node("c", 3)],
        [
            { source: "a", target: "b", weight: 3 },
            { source: "a", target: "c", weight: 1 },
        ],
    );

    const result = applyPlan(planFor(1), input);

    assert.equal(result.nodes.length, 3);
    assert.deepEqual(result.links, [{ source: "a", target: "b", weight: 3 }]);
});

test("уровень 2 оставляет 60 самых поющих и выкидывает связи на отброшенных", () => {
    const nodes = Array.from({ length: 70 }, (_, index) => node(`u${index}`, 70 - index));
    const links = [
        { source: "u0", target: "u1", weight: 2 },
        { source: "u0", target: "u69", weight: 9 },
    ];

    const result = applyPlan(planFor(2), data(nodes, links));

    assert.equal(result.nodes.length, 60);
    assert.equal(result.nodes[0].id, "u0");
    assert.equal(result.nodes[59].id, "u59");
    assert.deepEqual(result.links, [{ source: "u0", target: "u1", weight: 2 }]);
});

test("applyPlan не мутирует исходные данные", () => {
    const input = data([node("b", 1), node("a", 9)], [{ source: "a", target: "b", weight: 1 }]);
    const snapshot = JSON.stringify(input);

    applyPlan(planFor(2), input);

    assert.equal(JSON.stringify(input), snapshot);
});

test("нормальный fps не включает деградацию", () => {
    const input = data([node("a", 3), node("b", 2)], [{ source: "a", target: "b", weight: 1 }]);

    assert.equal(chooseLevel(60, 0, input), 0);
    assert.equal(chooseLevel(55, 0, input), 0);
    assert.equal(chooseLevel(Number.NaN, 0, input), 0);
    assert.equal(chooseLevel(0, 0, input), 0);
});

test("низкий fps сначала снимает слабые связи, а не людей", () => {
    const input = data(
        [node("a", 3), node("b", 2), node("c", 1)],
        [
            { source: "a", target: "b", weight: 2 },
            { source: "b", target: "c", weight: 1 },
        ],
    );

    assert.equal(chooseLevel(30, 0, input), 1);
});

test("если слабых связей нет, уровень 1 пропускается", () => {
    const input = data(
        Array.from({ length: 70 }, (_, index) => node(`u${index}`, 70 - index)),
        [{ source: "u0", target: "u1", weight: 4 }],
    );

    assert.equal(chooseLevel(30, 0, input), 2);
});

test("дальше по лестнице: 2 -> 3 при повторном замере", () => {
    const input = data(
        Array.from({ length: 80 }, (_, index) => node(`u${index}`, 80 - index)),
        [{ source: "u0", target: "u1", weight: 5 }],
    );

    assert.equal(chooseLevel(20, 2, input), 3);
});

test("маленький граф не деградирует: упрощать нечего", () => {
    const input = data(
        [node("a", 3), node("b", 2)],
        [{ source: "a", target: "b", weight: 3 }],
    );

    assert.equal(chooseLevel(12, 0, input), 0);
});
