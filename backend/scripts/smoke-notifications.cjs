const assert = require("node:assert/strict");
const { randomUUID } = require("node:crypto");
const { HubConnectionBuilder, HttpTransportType } = require("@microsoft/signalr");

const webapi = process.env.SMOKE_API_URL ?? "http://127.0.0.1:5080";
const realtime = process.env.SMOKE_REALTIME_URL ?? "http://127.0.0.1:5082";
const hubUrl = new URL("/hubs/notifications", realtime);

async function call(path, { method = "GET", data, token, traceparent, correlationId } = {}) {
  const response = await fetch(new URL(`/api/${path}`, webapi), {
    method,
    headers: {
      ...(traceparent ? { traceparent } : {}),
      ...(correlationId ? { "X-Correlation-ID": correlationId } : {}),
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
      ...(data ? { "Content-Type": "application/json" } : {})
    },
    body: data ? JSON.stringify(data) : undefined,
    signal: AbortSignal.timeout(10000)
  });
  assert.ok(response.ok, `${method} ${path} returned ${response.status}`);
  if (correlationId) assert.equal(response.headers.get("X-Correlation-ID"), correlationId);
  return response.status === 204 ? undefined : response.json();
}

async function account(role) {
  const { accessToken } = await call("auth/register", {
    method: "POST",
    data: { email: `${role}-${randomUUID()}@example.test`, password: randomUUID(), displayName: role }
  });
  return (path, options) => call(path, { ...options, token: accessToken });
}

async function connect(token) {
  const connection = new HubConnectionBuilder()
    .withUrl(hubUrl.href, { accessTokenFactory: () => token, transport: HttpTransportType.LongPolling })
    .build();

  let revision = 0;
  let wake;
  connection.on("NotificationsChanged", () => { revision++; wake?.(); });
  await connection.start();

  return {
    connection,
    mark: () => revision,
    async waitForChange(after) {
      if (revision > after) return;
      let timer;
      try {
        await new Promise((resolve, reject) => {
          wake = resolve;
          timer = setTimeout(() => reject(new Error("SignalR event timed out")), 20000);
        });
      } finally {
        clearTimeout(timer);
        wake = undefined;
      }
    }
  };
}

async function run() {
  const anonymous = await fetch(new URL(hubUrl.href + "/negotiate?negotiateVersion=1"), {
    method: "POST", signal: AbortSignal.timeout(10000)
  });
  assert.equal(anonymous.status, 401);

  const sellerAuth = await call("auth/register", { method: "POST", data: {
    email: `seller-${randomUUID()}@example.test`, password: randomUUID(), displayName: "Seller Smoke"
  } });
  const seller = (path, opts) => call(path, { ...opts, token: sellerAuth.accessToken });
  const buyer = await account("Buyer");
  const [category] = await seller("categories");
  const listing = await seller("listings", { method: "POST", data: {
    title: "Камера для проверки", description: "Тестовое объявление для проверки доставки уведомлений",
    price: 750, condition: "good", categoryId: category.id, location: "Dubai"
  } });
  await seller(`listings/${listing.id}/publish`, { method: "POST" });
  const thread = await buyer("conversations", { method: "POST", data: { listingId: listing.id } });
  const stream = await connect(sellerAuth.accessToken);
  try {
    let before = stream.mark();
    const traceId = randomUUID().replaceAll("-", "");
    await buyer(`conversations/${thread.id}/messages`, {
      method: "POST", data: { text: "Доступно?" }, traceparent: `00-${traceId}-0123456789abcdef-01`,
      correlationId: randomUUID()
    });
    await stream.waitForChange(before);
    const notifications = await seller("notifications");
    assert.equal(notifications.unreadCount, 1);
    const [item] = notifications.notifications;
    assert.equal(item.type, "message");
    assert.equal(item.href, `/chat/${thread.id}`);
    assert.equal((await buyer("notifications")).unreadCount, 0);
    before = stream.mark();
    await seller(`notifications/${item.id}/read`, { method: "PUT" });
    await stream.waitForChange(before);
    assert.equal((await seller("notifications")).unreadCount, 0);
    console.log(`WebAPI → RabbitMQ → Worker → PostgreSQL → Realtime: notification and read status verified. Trace ID ${traceId}`);
  } finally {
    await stream.connection.stop();
  }
}

run().catch(error => { console.error(error); process.exitCode = 1; });
