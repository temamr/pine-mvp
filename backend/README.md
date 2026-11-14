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
