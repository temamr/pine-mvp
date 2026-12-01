import { NextRequest, NextResponse } from "next/server";
import { pineEnabled } from "@/lib/pine/mode";

const cookie = "pine_session";
const id = "[0-9a-f-]{36}";
const routes: Record<string, string[]> = {
  GET: ["notifications", "realtime/notifications", "profile", "categories", "listings", `listings/${id}`, `media/${id}`, "favorites", "conversations",
    `conversations/${id}/(messages|offers)`, `conversations/${id}/images/${id}`],
  POST: ["realtime/notifications(/negotiate)?", "auth/(login|register)", "listings", `listings/${id}/(publish|images)`, "conversations",
    `conversations/${id}/(messages|images|offers)`, `conversations/${id}/offers/${id}/(counter|accept|decline)`],
  PUT: [`notifications/(${id}/)?read`, "profile", `(listings|favorites)/${id}`],
  DELETE: ["realtime/notifications", `(listings|favorites)/${id}`]
};

async function request(req: NextRequest, { params }: { params: { path: string[] } }) {
  if (!pineEnabled) return new NextResponse(null, { status: 404 });
  const path = params.path.join("/");
  const browserOrigin = process.env.PINE_FRONTEND_ORIGIN ?? req.nextUrl.origin;
  if (req.method !== "GET" && req.headers.get("origin") !== browserOrigin)
    return new NextResponse(null, { status: 403 });

  const auth = path === "auth/login" || path === "auth/register";
  if (req.method === "POST" && path === "auth/logout") {
    const res = new NextResponse(null, { status: 204 });
    res.cookies.delete(cookie);
    return res;
  }
  if (!routes[req.method]?.some((route) => new RegExp(`^(?:${route})$`).test(path)))
    return new NextResponse(null, { status: 404 });

  const headers = new Headers();
  const token = req.cookies.get(cookie)?.value;
  if (token && !auth) headers.set("Authorization", `Bearer ${token}`);
  const contentType = req.headers.get("content-type");
  if (contentType) headers.set("Content-Type", contentType);
  const options: RequestInit & { duplex?: "half" } = {
    method: req.method, headers, cache: "no-store", redirect: "error", signal: AbortSignal.timeout(20000)
  };
  if (req.body && req.method !== "GET") {
    let size = 0;
    options.body = req.body.pipeThrough(new TransformStream<Uint8Array, Uint8Array>({
      transform(chunk, controller) {
        size += chunk.byteLength;
        if (size > 6 * 1024 * 1024) controller.error(new Error("Request too large"));
        else controller.enqueue(chunk);
      }
    }));
    options.duplex = "half";
  }

  try {
    const realtime = path.startsWith("realtime/");
    const origin = realtime
      ? process.env.PINE_REALTIME_URL ?? "http://127.0.0.1:5082"
      : process.env.PINE_API_URL ?? "http://127.0.0.1:5080";
    const upstreamPath = realtime ? path.replace(/^realtime\//, "/hubs/") : `/api/${path}`;
    const upstream = await fetch(new URL(upstreamPath + req.nextUrl.search, origin), options);
    if (auth && upstream.ok) {
      const { accessToken, expiresAt } = await upstream.json() as { accessToken: string; expiresAt: string };
      const res = new NextResponse(null, { status: 204 });
      res.cookies.set(cookie, accessToken, {
        httpOnly: true, sameSite: "lax", secure: req.nextUrl.protocol === "https:",
        path: "/", expires: new Date(expiresAt)
      });
      return res;
    }
    const res = new NextResponse(upstream.body, {
      status: upstream.status,
      headers: {
        "content-type": upstream.headers.get("content-type") ?? "application/octet-stream",
        "cache-control": "private, no-store",
        "x-content-type-options": "nosniff"
      }
    });
    if (upstream.status === 401 && token && !auth) res.cookies.delete(cookie);
    return res;
  } catch {
    return NextResponse.json({ title: "API Pine недоступен или превышен размер запроса" }, { status: 502 });
  }
}

export { request as GET, request as POST, request as PUT, request as DELETE };
