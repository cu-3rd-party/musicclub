/// Движение на экране рекапа: анимации только transform/opacity, и только пока браузер
/// не попросил «меньше движения» и телефон не слабый (≤4 ГБ памяти или ≤4 ядра).

let cachedReduced: boolean | null = null;
let cachedLowPower: boolean | null = null;

export function prefersReducedMotion(): boolean {
    if (typeof window === "undefined") return true;
    if (cachedReduced === null) {
        cachedReduced = window.matchMedia?.("(prefers-reduced-motion: reduce)").matches ?? false;
    }
    return cachedReduced;
}

export function isLowPowerDevice(): boolean {
    if (typeof window === "undefined") return true;
    if (cachedLowPower === null) {
        const memory = (navigator as Navigator & { deviceMemory?: number }).deviceMemory ?? 8;
        const cores = navigator.hardwareConcurrency ?? 8;
        cachedLowPower = memory <= 4 || cores <= 4;
    }
    return cachedLowPower;
}

/**
 * Нужно ли анимировать экран. Счётчики (count-up) дешёвые — их оставляем и на слабых телефонах,
 * а «тяжёлые» эффекты (размытие текста, появление блоков) на них отключаем.
 */
export function motionMode(): { counters: boolean; effects: boolean } {
    const reduced = prefersReducedMotion();
    const lowPower = isLowPowerDevice();

    return {
        counters: !reduced,
        effects: !reduced && !lowPower,
    };
}
