---
description: Этап 12 — портируемость Core, Stream-перегрузки, WorldTransfer
agent: coder
---

Skill: ui-contracts (§Портируемость) + ops (§.bsbuild).

Сделай аудит Core: только BCL, Path.Combine, без Windows API, без хардкода разделителей и регистра.
Stream-перегрузки BsBuildReader/Writer (работать без локального пути).
WorldTransfer: pack мира в zip-поток / unpack из zip-потока.
CLI world pack --world --out, world unpack --file --folder (через runner, бэкап при unpack в непустую папку).
Сборка Core под net8.0-android — только если workload установлен, иначе зафиксировать в отчёте.
Headless: pack→unpack → байты 1:1; stream-перегрузки идентичны файловым;
аудит-отчёт: найденные и устранённые платформенные зависимости (или «не найдено»).
Игровых проверок нет. UI/APK не делать — это designer.
В отчёте опиши Android-схему хранения для пользователя и designer.
Статус: ready.
