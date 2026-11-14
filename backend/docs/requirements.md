**Требования к проекту**

Проект должен соответствовать промышленным стандартам разработки микросервисных систем. Ниже представлены детальные требования к архитектуре, стеку, инфраструктуре и качеству реализации:

## Стек и инфраструктура

- **Язык/фреймворк:** C#, ASP.NET Core.
- **Архитектура:** микросервисы (мин. 3), Docker + Kubernetes.
- **Деплой:** minikube (локально) или Яндекс Облако (опционально).
- **Очереди:** RabbitMQ + MassTransit.
- **Конфигурация:** env-переменные, секреты вне репозитория.
- **Логи:** Serilog → stdout (JSON) → ELK.
- **Метрики:** Prometheus (/metrics).
- **Трассировки:** OpenTelemetry → Jaeger.
- **CI/CD:** GitHub Actions / GitLab CI (build, test, lint, docker, deploy).

## Сервисы

1. **WebAPI (REST)** — CRUD, публикация событий в RabbitMQ, **аутентификация (JWT / OAuth / др.)**.
2. **Worker** — фоновая обработка из очереди, периодические задачи, idempotency, lease-блокировки.
3. **SignalR** — real-time уведомления клиентам.

## Общие требования к сервисам

- Контейнеризация (Dockerfile + K8s манифесты).
- HTTP на 0.0.0.0:80, health/readiness endpoints.
- Конфигурация из env (DB, MQ, telemetry, feature flags).
- Логи в stdout (Serilog, JSON, correlationId, traceId).
- Метрики Prometheus, трассировки OpenTelemetry.
- Unit- и интеграционные тесты.

## База данных

- Любая БД (например, MongoDB).
- Минимальная схема: Users, Tasks/Jobs, Events/Logs.
- Индексы для частых запросов (описать в отчёте).
- Транзакции/атомарность при необходимости.
- State management: status, attempts, lastUpdated; lease-механизм для Worker.

## Очереди (RabbitMQ + MassTransit)

- Топология exchange/queue в README.
- Обработка ошибок: retry, DLQ, poison-messages.
- Сценарии: события создания/обновления, асинхронные задачи, нотификации SignalR.

## Телеметрия

- **Метрики:** HTTP duration, success/error, queue lengths, job durations, кастомные (tasks_pending_total).
- **Логи:** уровни, correlationId, traceId; ELK-конфигурация в отчёте.
- **Трассировки:** propagation через HTTP, RabbitMQ, SignalR; пример трассы WebAPI → Worker → DB.

## CI/CD

- **CI:** сборка, тесты, линтеры, стат. анализ; каждый PR проходит CI.
- **CD:** деплой в minikube или Яндекс Облако (build → push → apply K8s); Helm/kustomize опционально.
- **Pipeline:** build, test, lint, docker-build, push, deploy.
- Секреты через CI/K8s Secrets.
- Документация: локальный запуск (make/scripts).

## Тестирование

- **Unit:** бизнес-логика (>60% покрытия).
- **Integration:** REST endpoints, RabbitMQ publisher/consumer, БД.
- **E2E (опц.):** API → Worker → БД + SignalR.

## Безопасность

- **Аутентификация и авторизация** (JWT, OAuth или др.).
- Валидация входных данных.
- Глобальный middleware для обработки исключений.
- Rate limiting (опц.).
- Секреты через K8s Secrets / CI.
