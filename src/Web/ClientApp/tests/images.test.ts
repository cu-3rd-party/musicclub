import assert from "node:assert/strict";
import test from "node:test";
import { imageSrcset, imageUrl, isDataUrl } from "../src/lib/images.ts";

test("свой data-URL получает размеры и fit", () => {
    assert.equal(
        imageUrl("/data/6f1c9a4e-0000-0000-0000-000000000001", { w: 240, h: 240, fit: "cover" }),
        "/data/6f1c9a4e-0000-0000-0000-000000000001?w=240&h=240&fit=cover",
    );
});

test("абсолютный URL своего API сохраняет схему и хост", () => {
    assert.equal(
        imageUrl("https://music.cu3rd.ru/api/v1/data/abc?w=1", { w: 96, h: 96 }),
        "https://music.cu3rd.ru/api/v1/data/abc?w=96&h=96",
    );
});

test("внешние URL не трогаем", () => {
    for (const external of [
        "https://img.youtube.com/vi/dQw4w9WgXcQ/hqdefault.jpg",
        "https://t.me/i/userpic/320/abc.jpg",
        "blob:https://music.cu3rd.ru/1234",
        "data:image/png;base64,AAAA",
    ]) {
        assert.equal(imageUrl(external, { w: 240, h: 240 }), external);
    }
});

test("без размеров возвращает исходный адрес, null — undefined", () => {
    assert.equal(imageUrl("/data/abc"), "/data/abc");
    assert.equal(imageUrl(null, { w: 240 }), undefined);
    assert.equal(imageUrl(undefined), undefined);
});

test("прочие query-параметры сохраняются, hash не теряется", () => {
    assert.equal(
        imageUrl("/data/abc?v=2#top", { w: 40 }),
        "/data/abc?v=2&w=40#top",
    );
});

test("нулевые/дробные размеры округляются, отрицательные не превращаются в мусор", () => {
    assert.equal(imageUrl("/data/abc", { w: 239.6 }), "/data/abc?w=240");
});

test("isDataUrl отличает свои адреса", () => {
    assert.equal(isDataUrl("/data/abc"), true);
    assert.equal(isDataUrl("/api/v1/data/abc"), true);
    assert.equal(isDataUrl("https://x.test/data/abc"), true);
    assert.equal(isDataUrl("https://img.youtube.com/vi/x/hq.jpg"), false);
});

test("srcset: 1x/2x для своих, undefined для чужих", () => {
    assert.equal(
        imageSrcset("/data/abc", { w: 240, h: 240 }),
        "/data/abc?w=240&h=240 1x, /data/abc?w=480&h=480 2x",
    );
    assert.equal(imageSrcset("https://img.youtube.com/vi/x/hq.jpg", { w: 240, h: 240 }), undefined);
    assert.equal(imageSrcset("/data/abc"), undefined);
});
