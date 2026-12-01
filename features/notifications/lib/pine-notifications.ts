"use client";

import { HubConnectionBuilder, HttpTransportType } from "@microsoft/signalr";
import type { Notification } from "@/lib/domain";
import { PineError, pine } from "@/lib/pine/api";

type Snapshot = { userId: string | null; notifications: Notification[]; unreadCount: number };

export async function fetchPineNotifications(): Promise<Snapshot> {
  try {
    return await pine<Snapshot>("notifications");
  } catch (error) {
    if (error instanceof PineError && error.status === 401) {
      return { userId: null, notifications: [], unreadCount: 0 };
    }
    throw error;
  }
}

export function markPineNotificationRead(id: string) {
  return pine<Notification>(`notifications/${id}/read`, "PUT");
}

export function markAllPineNotificationsRead() {
  return pine("notifications/read", "PUT");
}

function startSubscription(onChange: () => void) {
  const connection = new HubConnectionBuilder()
    .withUrl("/api/pine/realtime/notifications", { transport: HttpTransportType.LongPolling })
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: () => 3000 })
    .build();

  let active = true;
  let retry: ReturnType<typeof setTimeout>;
  const refresh = () => { if (active) onChange(); };
  connection.on("NotificationsChanged", refresh);
  connection.onreconnected(refresh);
  connection.onclose(() => { if (active) retry = setTimeout(() => void start(), 3000); });

  async function start() {
    try {
      await connection.start();
    } catch {
      if (active) retry = setTimeout(() => void start(), 3000);
    }
    refresh();
  }

  void start();
  return () => {
    active = false;
    clearTimeout(retry);
    void connection.stop().catch(() => undefined);
  };
}

const subscribers = new Set<() => void>();
let stop: (() => void) | undefined;

export function subscribeToPineNotifications(onChange: () => void) {
  subscribers.add(onChange);
  stop ??= startSubscription(() => subscribers.forEach(handler => handler()));

  return () => {
    subscribers.delete(onChange);
    if (!subscribers.size) {
      stop?.();
      stop = undefined;
    }
  };
}
