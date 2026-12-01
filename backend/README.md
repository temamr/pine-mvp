# Pine Backend

[Требования к проекту](docs/requirements.md).

ASP.NET Core .NET 10 и PostgreSQL. WebAPI обслуживает REST и JWT. Worker обрабатывает события RabbitMQ и фоновые задачи. Realtime доставляет сигналы об обновлении уведомлений через SignalR.

Из backend выполните make init и make up. Compose поднимает PostgreSQL, применяет миграции и запускает сервисы. API доступен на http://localhost:5080, OpenAPI на /openapi/v1.json. JWT передаётся в Authorization: Bearer. Регистрация и вход доступны через POST /api/auth/register и /api/auth/login. Собственный профиль доступен через GET и PUT /api/profile.

Для проверок задайте PINE_TEST_DATABASE для тестового PostgreSQL с правом создания баз и выполните make check. Команда запускает unit-тесты
отдельно, затем выполняет полный набор. Для обоих прогонов проверяется
порог покрытия строк бизнес-логики выше 60%. Секреты хранятся в локальном .env.

## Каталог

GET /api/categories возвращает категории. GET /api/listings поддерживает поиск, фильтры, сортировку и параметры page и pageSize. Параметр mine=true показывает объявления владельца после входа. GET /api/listings/{id} возвращает карточку и ссылки на изображения.

POST /api/listings создаёт черновик. PUT и DELETE /api/listings/{id} доступны владельцу. POST /api/listings/{id}/publish публикует черновик владельца. PUT возвращает объявление в черновик для повторной публикации. POST /api/listings/{id}/images принимает multipart с полем file, GET /api/media/{id} проверяет видимость объявления. GET /api/favorites и PUT/DELETE /api/favorites/{id} управляют избранным.

## Чат покупателя и продавца

POST /api/conversations с listingId открывает диалог покупателя с продавцом и возвращает существующий диалог при повторе. GET /api/conversations возвращает список диалогов с пагинацией. GET и POST /api/conversations/{id}/messages читают и отправляют сообщения. Для изображений используйте POST /api/conversations/{id}/images с полем file и GET /api/conversations/{id}/images/{messageId}. Изображения до 5 МиБ хранятся в PostgreSQL и доступны участникам. История возвращает сообщения от новых к старым. PUT /api/conversations/{id}/hidden скрывает диалог из списка только для текущего пользователя. Участники сохраняют доступ к истории. Удаление объявления каскадно удаляет его диалоги и вложения.

Уникальный индекс (ListingId, BuyerId) исключает повторный диалог. Индексы (BuyerId, CreatedAt) и (SellerId, CreatedAt) поддерживают списки участников, а (ConversationId, CreatedAt, Id) поддерживает чтение истории.

## Торг

Все маршруты расположены под /api/conversations/{conversationId}/offers. GET возвращает историю с page и pageSize. POST с полем amount создаёт предложение покупателя. POST /{offerId}/counter с amount создаёт встречное предложение от получателя. POST /{offerId}/accept и POST /{offerId}/decline доступны получателю. Цена в валюте объявления и содержит до двух знаков после запятой. Одновременно открыт один оффер на диалог. История сохраняет предыдущие предложения.

Принятие в одной транзакции резервирует объявление, закрывает конкурирующие предложения и создаёт запись сделки со статусом reserved. Повторное принятие возвращает ту же сделку. Сделку нельзя завершить или отменить через API этого этапа. JSON принятия содержит offer и deal. При отказе deal равен null. PostgreSQL блокирует строку объявления на время команды торга. Уникальный индекс по ListingId в Deals исключает две сделки на объявление, а частичный уникальный индекс в Offers обеспечивает один открытый оффер на диалог. Аудит пишется в Events в той же транзакции.

## Очередь событий маркетплейса

Docker Compose запускает RabbitMQ с постоянным томом. Для существующего
`backend/.env` задайте отдельный случайный `RABBITMQ_PASSWORD`.
`make init` добавляет этот секрет при первом запуске. Для запуска WebAPI
вне Compose адрес брокера задаётся через `RabbitMq__Host`,
`RabbitMq__Username` и `RabbitMq__Password`. Необязательный
`RabbitMq__VirtualHost` по умолчанию равен `/`, а `RabbitMq__Port` — `5672`.
При подключении с хоста к брокеру из Compose используйте порт `55672`. Без адреса брокера
WebAPI работает в локальном режиме без отправки событий.

WebAPI записывает команды отправки в PostgreSQL вместе с сообщением,
оффером или резервированием. MassTransit доставляет их после коммита.
Адрес `queue:pine-marketplace-events` создаёт durable exchange и
одноимённую очередь с привязкой. Очередь принимает события до подключения
Worker. Повторная доставка возможна. Обработчик использует `EventId`
для идемпотентности.

| Событие | Получатель |
|---|---|
| `message.sent` | Второй участник чата, в том числе при отправке фото |
| `offer.created`, `offer.countered` | Второй участник торга |
| `offer.accepted`, `offer.declined` | Автор предложения |
| `deal.reserved` | Автор принятого предложения |

Проверка первого этапа в интерфейсе RabbitMQ на
`http://localhost:15672` доступна под пользователем `pine`.
Чтобы увидеть сообщение в очереди, временно остановите Worker командой
`docker compose stop worker`, отправьте сообщение в чате и откройте
`pine-marketplace-events`. Используйте режим возврата сообщения
в очередь при просмотре. Затем запустите Worker командой
`docker compose start worker`.

## Pine.Worker

Worker читает `pine-marketplace-events` и подтверждает доставку после записи
задачи в PostgreSQL. `Jobs.Id` совпадает с `EventId`: повторная доставка
находит ту же задачу. Неизвестные события и сообщения с некорректными
идентификаторами попадают в `pine-marketplace-events_error` без повторов.
Временные ошибки consumer повторяются через 1, 3 и 10 секунд перед
отправкой в ту же очередь ошибок.

Периодический обработчик забирает готовые задачи через `FOR UPDATE SKIP LOCKED`.
Аренда действует 30 секунд. После её истечения задачу может забрать
другой экземпляр. Уникальный идентификатор аренды защищает от завершения
прежним владельцем. Запись уведомления и завершение задачи выполняются
одним запросом PostgreSQL. После ошибки время следующей попытки растёт
экспоненциально. После пятой попытки задача получает статус `failed`.

В Compose Worker доступен на `http://localhost:5081`. При отдельном запуске
ему нужны те же настройки RabbitMQ и PostgreSQL, что и WebAPI.
Readiness проверяет наличие таблиц и состояние подключения к RabbitMQ.
`/metrics` содержит `tasks_pending_total`, длительность обработки задач
и счётчики завершений и ошибок. Фоновые задачи хранят ссылку на trace
consumer, чтобы связать обработку после записи в БД с исходным событием.

## Pine.Realtime

WebAPI возвращает последние 100 уведомлений и общий счётчик непрочитанных
через `GET /api/notifications`. `PUT /api/notifications/{id}/read`
отмечает одно, `PUT /api/notifications/read` — все уведомления аккаунта.
Получатель определяется по JWT.

После коммита PostgreSQL посылает идентификатор получателя в канал
`pine_notifications_changed`. При создании уведомления сигнал также несёт
идентификатор события и контекст исходной трассы. Pine.Realtime подписывается через `LISTEN`
и вызывает `NotificationsChanged` только у подключений этого аккаунта.
Клиент загружает историю через WebAPI при подключении и после сигнала.
После восстановления подписки на PostgreSQL сервис просит подключённых
клиентов перечитать историю. История хранится в PostgreSQL.

SignalR использует Long Polling с ожиданием до 10 секунд через прокси
Next.js. Браузер передаёт серверную cookie, прокси передаёт JWT в
`Authorization`. WebAPI и Realtime используют общий ключ, issuer и audience.
В Compose Realtime слушает `http://localhost:5082`. Для другого адреса
задайте `PINE_REALTIME_URL` в окружении Next.js.

## Проверка и наблюдаемость в Compose

Сначала в корне репозитория выполните `npm ci`. Из каталога `backend`
запустите `make init` при первом запуске и `make up` для сборки и запуска.
При наличии `.env` используйте действующие локальные секреты. Из корня
репозитория запустите Pine через Next.js:

```sh
NEXT_PUBLIC_DATA_SOURCE=pine PINE_API_URL=http://127.0.0.1:5080 \
  PINE_REALTIME_URL=http://127.0.0.1:5082 npm run dev -- --hostname localhost
```

Контрольный сценарий с двумя тестовыми аккаунтами можно выполнить из корня
командой `node backend/scripts/smoke-notifications.cjs`. Скрипт создаёт
уникальные тестовые записи, проверяет SignalR, уведомление получателя
и отметку о прочтении. Используйте отдельную базу для проверок.

| Компонент | Адрес и пример проверки |
|---|---|
| WebAPI, Worker, Realtime | Порты 5080, 5081 и 5082, маршруты `/health/live`, `/health/ready` и `/metrics` |
| Prometheus | `http://localhost:9090`, запросы `up`, `tasks_pending_total` и `rabbitmq_queue_messages_ready` |
| Jaeger | `http://localhost:16686`, сервис `Pine.WebApi`, операция HTTP отправки сообщения и участки `notification.persist`, `notification.signalr` |
| RabbitMQ Management | `http://localhost:15672`, очереди `pine-marketplace-events` и `pine-marketplace-events_error` |

Trace ID печатается в конце контрольного сценария. Для прямого перехода к
результату используйте `http://localhost:16686/trace/<trace-id>`.

Для просмотра JSON-логов в Kibana запустите из `backend`:

```sh
docker compose -f compose.yaml -f compose.elk.yaml up -d
```

Контейнеры отправляют stdout через Docker GELF на локальный порт 12201.
Logstash разбирает записи Serilog и сохраняет их в индекс `pine-logs-*`.
Откройте `http://localhost:5601`, создайте представление данных
`pine-logs-*` с полем времени `@timestamp` и фильтруйте по
`pine.service`, `pine.traceId` или `pine.correlationId`.
Этот локальный контур работает на loopback и использует Elasticsearch
с отключённой аутентификацией. В базовом Compose журналы доступны через
`docker compose logs`.

## Локальный Kubernetes и CI

После запуска Minikube примените манифесты с помощью цели make:

```sh
minikube start -p pine --driver=docker --container-runtime=containerd --kubernetes-version=v1.34.0
make -C backend init
make -C backend minikube-deploy
```

Повторный запуск использует существующий `backend/.env`. Скрипт собирает
образы, загружает их в Minikube, применяет миграции отдельным Job и ждёт
готовности трёх Deployments. Секреты поступают из локального файла в
Kubernetes Secret. PostgreSQL, RabbitMQ и фотографии объявлений используют PVC.
Локальный профиль рассчитан на одну реплику каждого сервиса.

Для подключения фронтенда откройте два терминала и выполните:

```sh
minikube -p pine kubectl -- -n pine port-forward service/webapi 5080:80
minikube -p pine kubectl -- -n pine port-forward service/realtime 5082:80
```

Используйте ту же команду запуска Next.js, что для Compose. Для доступа к
Prometheus и Jaeger пробросьте порты 9090 и 16686 соответствующих сервисов.

GitHub Actions проверяет TypeScript, ESLint, сборку Next.js, форматирование,
сборку и тесты .NET, затем поднимает Minikube и проверяет цепочку доставки.
Публикацию образов в GHCR можно включить вручную для ветки main после
прохождения проверок.
