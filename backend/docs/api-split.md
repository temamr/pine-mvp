# Разделение Pine.WebApi

`Pine.WebApi` запускается в Docker и Kubernetes с разными ролями. У каждого прикладного процесса свой набор HTTP-контроллеров, readiness, метрики и имя в трассировке.

| Процесс | Зона ответственности | Маршруты |
| --- | --- | --- |
| Pine.Accounts | Регистрация, выпуск JWT, профиль | `/api/auth/*`, `/api/profile` |
| Pine.Catalog | Каталог, объявления, фотографии, избранное | `/api/categories`, `/api/listings/*`, `/api/media/*`, `/api/favorites/*` |
| Pine.Conversations | Диалоги, сообщения, вложения, торг, резерв и outbox | `/api/conversations/*` |
| Pine.Notifications | История уведомлений, счётчик и отметки о прочтении | `/api/notifications/*` |
| Pine.Worker | Очередь и обработка задач уведомлений | Фоновый процесс |
| Pine.Realtime | Доставка сигналов в браузер | `/hubs/notifications` |

Pine.Gateway маршрутизирует REST-запросы через YARP, а его readiness проверяет четыре HTTP-сервиса. Один X-Correlation-ID передаётся от шлюза в сервис и возвращается клиенту. Для фронтенда сохраняются прежние URL, модели ответов, способ входа и путь к SignalR. Сводная спецификация доступна по `/openapi/v1.json`. [Роли](../src/Pine.WebApi/Deployment/ApiRole.cs) · [Маршрутизация](../src/Pine.WebApi/Deployment/ApiGateway.cs)

Эта итерация разделяет запуск и HTTP-доступ. Роли используют общий образ и одну PostgreSQL со схемой и миграциями Pine. Принятие предложения, создание сделки, резерв объявления и запись outbox остаются в одной транзакции. Каталог подключает отдельный том фотографий. Разделение схем и релизов можно делать после выделения межсервисного контракта на резерв. [Сделка и резерв](../src/Pine.WebApi/Offers.cs)

## Локальный запуск

Из каталога `backend` с запущенным Docker:

```sh
[ -f .env ] || sh scripts/init-env.sh
docker compose -f compose.yaml -f compose.demo.yaml up -d --build
docker compose -f compose.yaml -f compose.demo.yaml ps
curl --fail http://localhost:5080/health/ready
node scripts/smoke-notifications.cjs
```

Команда проверки уведомлений создаёт синтетические записи. Для стенда, на котором проводят показ, используй подготовленную карточку и пару продавец–покупатель. Полные проверки запускай на отдельных данных. Интерфейс доступен на `http://localhost:13006`. Для ELK добавь `-f compose.elk.yaml` к командам Compose.

`make minikube-deploy` из `backend` использует те же роли. В режиме запуска `.NET` напрямую `Pine__Role=All` сохраняет прежний объединённый хост для локальных проверок. [Compose](../compose.yaml) · [Kubernetes](../k8s/apps.yaml) · [Тесты границ](../tests/Pine.Tests/ApiRoleTests.cs)
