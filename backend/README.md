# Pine Backend

[Требования к проекту](docs/requirements.md).

ASP.NET Core .NET 10 и PostgreSQL. WebAPI обслуживает вход и собственный профиль. Worker и Realtime предоставляют служебные маршруты.

Из backend выполните make init и make up. Compose поднимает PostgreSQL, применяет миграции и запускает сервисы. API доступен на http://localhost:5080, OpenAPI на /openapi/v1.json. JWT передаётся в Authorization: Bearer. Регистрация и вход доступны через POST /api/auth/register и /api/auth/login. Собственный профиль доступен через GET и PUT /api/profile.

Для проверок задайте PINE_TEST_DATABASE для тестового PostgreSQL с правом создания баз и выполните make check. Секреты хранятся в локальном .env.
