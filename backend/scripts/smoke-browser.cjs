const assert = require("node:assert/strict");
const { randomUUID } = require("node:crypto");
const { chromium } = require(process.env.PINE_PLAYWRIGHT_MODULE || "playwright");

const baseURL = process.env.SMOKE_SITE_URL || "http://localhost:13006";
const httpCredentials = process.env.PINE_PREVIEW_PASSWORD ? {
  username: process.env.PINE_PREVIEW_USER || "pine-demo",
  password: process.env.PINE_PREVIEW_PASSWORD,
  origin: new URL(baseURL).origin,
  send: "always"
} : undefined;
const demoOnly = process.argv.includes("--prepare-demo");
const suffix = randomUUID().slice(0, 8);
const title = demoOnly ? "Ноутбук Pine — демонстрация" : `Камера Pine ${suffix}`;
const photo = process.env.PINE_DEMO_PHOTO || {
  name: "test-photo.png",
  mimeType: "image/png",
  buffer: Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a0uUAAAAASUVORK5CYII=", "base64")
};

async function register(browser, role, displayName) {
  const account = await browser.newContext({ baseURL, httpCredentials, viewport: { width: 1440, height: 1000 } });
  const page = await account.newPage();
  const email = `${role}.${suffix}@example.test`;
  const password = `Pine-${randomUUID().slice(0, 12)}!`;
  await page.goto("/auth/sign-up");
  await page.getByLabel("Имя", { exact: true }).fill(displayName);
  await page.getByLabel("Email", { exact: true }).fill(email);
  await page.getByLabel("Пароль", { exact: true }).fill(password);
  await page.getByRole("checkbox").check();
  await Promise.all([
    page.waitForURL("**/profile"),
    page.getByRole("button", { name: "Создать аккаунт" }).click()
  ]);
  await page.getByRole("heading", { name: displayName, exact: true }).waitFor();
  return { account, page, email, password };
}

async function publish(page) {
  const next = page.getByRole("button", { name: "Далее", exact: true });
  await page.goto("/sell");
  await page.getByRole("button", { name: "Computers", exact: true }).click();
  await next.click();
  await page.locator('input[type="file"]').setInputFiles(photo);
  await next.click();
  await page.getByLabel("Название", { exact: true }).fill(title);
  await page.getByLabel("Описание", { exact: true }).fill("Демонстрационное объявление Pine для проверки чата и уведомлений.");
  await next.click();
  await page.getByPlaceholder("85000").fill("750");
  await page.getByRole("button", { name: "Локация", exact: true }).click();
  await page.getByLabel("Локация", { exact: true }).fill("Dubai Marina");
  await next.click();
  await page.getByRole("button", { name: "Опубликовать", exact: true }).click();
  await page.waitForURL(/\/listings\/[\da-f-]+$/);
  return page.url();
}

async function inbox(account) {
  const page = await account.newPage();
  const connected = page.waitForResponse(response => response.ok() &&
    response.url().includes("/api/pine/realtime/notifications/negotiate"));
  await page.goto("/notifications");
  await connected;
  await page.getByRole("heading", { name: "Уведомлений пока нет" }).waitFor();
  return page;
}

async function run() {
  const browser = await chromium.launch({ executablePath: process.env.PINE_CHROME_PATH, headless: true });
  try {
    const seller = await register(browser, "seller", "Алексей — продавец");
    const buyer = await register(browser, "buyer", "Мария — покупатель");
    const listing = await publish(seller.page);
    await buyer.page.goto(listing);
    await buyer.page.getByRole("heading", { name: title, exact: true }).waitFor();
    if (demoOnly) {
      console.log(JSON.stringify({ listing, seller: { email: seller.email, password: seller.password },
        buyer: { email: buyer.email, password: buyer.password } }, null, 2));
      return;
    }
    const [sellerInbox, buyerInbox] = await Promise.all([inbox(seller.account), inbox(buyer.account)]);
    await buyer.page.getByRole("button", { name: "Написать", exact: true }).filter({ visible: true }).click();
    await buyer.page.waitForURL(/\/chat\/[\da-f-]+$/);
    await buyer.page.getByText("Алексей — продавец", { exact: true }).first().waitFor();
    await buyer.page.getByRole("textbox", { name: "Сообщение", exact: true }).fill("Товар ещё доступен?");
    await buyer.page.getByRole("button", { name: "Отправить", exact: true }).click();
    await sellerInbox.getByRole("heading", { name: "Новое сообщение", exact: true }).waitFor();
    assert.equal(await buyerInbox.getByRole("heading", { name: "Уведомлений пока нет" }).count(), 1);
    await sellerInbox.getByRole("button", { name: "Прочитано", exact: true }).click();
    await sellerInbox.getByText(/^0 новых событий/).waitFor();
    await sellerInbox.reload();
    await sellerInbox.getByRole("heading", { name: "Новое сообщение", exact: true }).waitFor();
    await sellerInbox.getByText(/^0 новых событий/).waitFor();
    await buyer.page.getByRole("spinbutton", { name: "Цена предложения" }).fill("650");
    await buyer.page.getByRole("button", { name: "Предложить цену", exact: true }).click();
    await sellerInbox.getByRole("heading", { name: "Новое предложение", exact: true }).waitFor();
    await sellerInbox.getByRole("link", { name: "Открыть", exact: true }).first().click();
    await sellerInbox.waitForURL(/\/chat\/[\da-f-]+$/);
    await sellerInbox.getByText("Мария — покупатель", { exact: true }).first().waitFor();
    await sellerInbox.getByRole("button", { name: "Принять", exact: true }).click();
    await buyerInbox.getByRole("heading", { name: "Предложение принято", exact: true }).waitFor();
    await buyerInbox.getByRole("heading", { name: "Товар в резерве", exact: true }).waitFor();
    await buyer.page.goto(listing);
    await buyer.page.getByText("В резерве", { exact: true }).first().waitFor();
    if (httpCredentials) {
      const outside = await browser.newContext({ baseURL });
      const gate = await outside.request.get("/");
      assert.equal(gate.status(), 401);
      assert.match(gate.headers()["www-authenticate"], /^Basic /);
      await outside.close();
    }
    const anon = await browser.newContext({ baseURL, httpCredentials });
    const deny = await anon.request.post("/api/pine/realtime/notifications/negotiate?negotiateVersion=1", {
      headers: { origin: baseURL }
    });
    assert.equal(deny.status(), 401);
    console.log("Проверены регистрация, публикация с фото, чат и имена участников, адресные уведомления, прочтение, торг, резерв и отказ SignalR без входа.");
  } finally {
    await browser.close();
  }
}

run().catch(error => { console.error(error); process.exitCode = 1; });
