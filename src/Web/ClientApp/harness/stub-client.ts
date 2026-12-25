/**
 * Заглушка API для харнесса: вместо настоящих аватарок рисуем синтетические картинки
 * с разными оттенками — по ним видно, как сцена ведёт себя с цветом (и с ч/б в выборе).
 */

function hueOf(id: string): number {
    let hash = 0;
    for (let i = 0; i < id.length; i++)
        hash = (hash * 31 + id.charCodeAt(i)) % 100000;
    return hash % 360;
}

async function avatarBlob(id: string, size: number): Promise<Blob | null> {
    const canvas = document.createElement("canvas");
    canvas.width = size;
    canvas.height = size;
    const context = canvas.getContext("2d")!;
    const hue = hueOf(id);
    const gradient = context.createLinearGradient(0, 0, size, size);
    gradient.addColorStop(0, `hsl(${hue} 62% 58%)`);
    gradient.addColorStop(1, `hsl(${(hue + 48) % 360} 55% 34%)`);
    context.fillStyle = gradient;
    context.fillRect(0, 0, size, size);
    // «лицо»: тёмный круг, чтобы картинка читалась как аватарка
    context.fillStyle = "rgba(255,255,255,0.82)";
    context.beginPath();
    context.arc(size / 2, size * 0.62, size * 0.3, 0, Math.PI * 2);
    context.fill();
    context.beginPath();
    context.arc(size / 2, size * 0.32, size * 0.2, 0, Math.PI * 2);
    context.fill();
    return new Promise((resolve) => canvas.toBlob(resolve, "image/png"));
}

export const api = {
    async get<T>(
        path: string,
        config?: { params?: Record<string, string | number> },
    ): Promise<{ data: T }> {
        const id = path.replace("/api/v1/avatars/", "");
        const size = Number(config?.params?.w ?? 64);
        const blob = await avatarBlob(id, size);
        if (!blob) throw new Error("no blob");
        return { data: blob as unknown as T };
    },
};
