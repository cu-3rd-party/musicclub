#!/usr/bin/env python3
"""Какой образ пересобирать: смотрим, какие входы Docker-сборки изменились (без API хостинга)."""

import os
import subprocess
from pathlib import Path

# Бэкенд: .NET-решение целиком, кроме клиентского приложения (его собирает фронтенд-образ).
BACKEND_FILES = {
    "CuMusicClub.slnx",
    "Directory.Build.props",
    "Directory.Packages.props",
    ".dockerignore",
    "docker/backend/Dockerfile",
    "docker/backend/.dockerignore",
}
BACKEND_DIRS = ("src/Application/", "src/Domain/", "src/Infrastructure/", "src/Shared/", "src/Web/")
# src/Web/ClientApp собирается фронтенд-образом: правка UI не должна пересобирать бэкенд.
CLIENT_APP_DIR = "src/Web/ClientApp/"

FRONTEND_FILES = {"docker/frontend/Dockerfile", "docker/frontend/.dockerignore"}
FRONTEND_DIRS = (CLIENT_APP_DIR,)

# Правки самого пайплайна должны прогоняться сборкой обоих образов.
COMMON_FILES = {".forgejo/workflows/ci-cd.yml", ".ci/changes.py"}


def components(paths: list[str]) -> dict[str, bool]:
    common = any(path in COMMON_FILES for path in paths)
    return {
        "backend": common
        or any(path in BACKEND_FILES or (path.startswith(BACKEND_DIRS) and not path.startswith(CLIENT_APP_DIR)) for path in paths),
        "frontend": common or any(path in FRONTEND_FILES or path.startswith(FRONTEND_DIRS) for path in paths),
    }


def git(*args: str) -> str:
    return subprocess.check_output(["git", *args], text=True)


def changed_paths(event: str, before: str, base: str, head: str) -> list[str]:
    if event == "pull_request":
        # Сравниваем ветку PR с точкой ветвления, а не с изменениями в целевой ветке.
        before = git("merge-base", base, head).strip()
    elif event == "workflow_dispatch":
        # Ручной прогон смотрит последний коммит, в том числе на нестандартной ветке.
        parents = git("rev-list", "--parents", "-n", "1", head).split()
        before = parents[1] if len(parents) > 1 else ""

    if not before or set(before) == {"0"}:
        return git("ls-tree", "-r", "--name-only", "-z", head).split("\0")[:-1]
    # Переименование считаем удалением + добавлением, удалённые файлы тоже учитываем.
    return git("diff", "--name-only", "--no-renames", "-z", before, head).split("\0")[:-1]


def main() -> None:
    paths = changed_paths(
        os.environ["CI_EVENT_NAME"],
        os.environ.get("CI_BEFORE_SHA", ""),
        os.environ.get("CI_BASE_SHA", ""),
        os.environ["CI_HEAD_SHA"],
    )
    result = components(paths)
    for name, changed in result.items():
        print(f"{name}: {'changed' if changed else 'unchanged'}")
    output = os.environ.get("GITHUB_OUTPUT")
    if output:
        with Path(output).open("a") as stream:
            for name, changed in result.items():
                stream.write(f"{name}={str(changed).lower()}\n")


if __name__ == "__main__":
    main()
