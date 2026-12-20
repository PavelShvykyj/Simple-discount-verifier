# Журнал проверок FE-04

Прогон 20 декабря 2026 г. Ветка `codex/fe-04-frontend-readiness`, основа `1cd9aee`, локальные исправления FE-04.

## Сборка

`ng build --configuration production`

```text
Application bundle generation complete. [54.152 seconds] - 2026-12-20T10:11:38.171Z
Initial total | 1.20 MB | 233.47 kB
[WARNING] bundle initial exceeded maximum budget. Budget 650.00 kB was not met by 545.35 kB with a total of 1.20 MB.
```

Код завершения `0`. Артефакт сборки `frontend/dist/app/browser`.

## Линтер и тесты

`ng lint` и `ng test --watch=false`

```text
All files pass linting.
Test Files  26 passed (26)
     Tests  104 passed (104)
```

Проверка `enables issuance after prefill without edits or SMS` до исправления завершалась ошибкой `expected false to be true`. В итоговом прогоне она прошла.

## Админка с API

Chrome с эмуляцией экрана 320 px, SWA CLI 2.1.0, Functions Core Tools 4.2.2 и Azurite 3.38.0. Код завершения сценариев `0`.

```text
PASS SWA access for admin, denied for anonymous and authenticated non-admin
PASS full header title fits before the history icon
PASS real prefill, draft restoration, edited issuance, preserved discount profile and history; mobile 320px light/dark
PASS no existing profile, incorrect and correct SMS codes, real issuance and history
PASS unknown code, injected 503 and recovery, real 409 and refreshed state without duplicate issuance
```

В сценарии без анкеты браузер перехватывал запрос на отправку SMS. Поиск анкеты, чтение истории и выдача обращались к локальным Functions.
