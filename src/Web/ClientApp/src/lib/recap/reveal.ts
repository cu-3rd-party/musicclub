/**
 * Появление блока по IntersectionObserver: срабатывает один раз и только на transform/opacity.
 * Действие навешивает класс, CSS решает, что делать (см. .recap-reveal в style страницы рекапа).
 * Reduced motion / слабые устройства — блок сразу в конечном состоянии.
 */
export function reveal(node: HTMLElement, options: { disabled?: boolean } = {}) {
    if (typeof window === "undefined" || options.disabled || !("IntersectionObserver" in window)) {
        node.classList.add("is-revealed");
        return { destroy() {} };
    }

    const observer = new IntersectionObserver(
        (entries) => {
            for (const entry of entries) {
                if (!entry.isIntersecting) continue;
                node.classList.add("is-revealed");
                observer.disconnect();
                break;
            }
        },
        { threshold: 0.25, rootMargin: "0px 0px -10% 0px" },
    );

    observer.observe(node);

    return {
        destroy() {
            observer.disconnect();
        },
    };
}
