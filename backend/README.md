# Pine Backend

[Требования к проекту](docs/requirements.md).

ASP.NET Core .NET 10 и PostgreSQL. WebAPI обслуживает вход, профиль, каталог и объявления. Worker и Realtime предоставляют служебные маршруты.

Из backend выполните make init и make up. Compose поднимает PostgreSQL, применяет миграции и запускает сервисы. API доступен на http://localhost:5080, OpenAPI на /openapi/v1.json. JWT передаётся в Authorization: Bearer. Регистрация и вход доступны через POST /api/auth/register и /api/auth/login. Собственный профиль доступен через GET и PUT /api/profile.

Для проверок задайте PINE_TEST_DATABASE для тестового PostgreSQL с правом создания баз и выполните make check. Секреты хранятся в локальном .env.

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
Отправьте сообщение в чате и найдите его в очереди
`pine-marketplace-events`. Используйте режим возврата сообщения
в очередь при просмотре.
