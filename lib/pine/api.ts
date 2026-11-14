import type { Category, Listing, ListingCondition, ListingStatus, Money } from "@/lib/domain";

export class PineError extends Error {
  constructor(public readonly status: number, message: string) {
    super(message);
  }
}

export async function pine<T = void>(path: string, method = "GET", data?: unknown): Promise<T> {
  const isForm = data instanceof FormData;
  const res = await fetch(`/api/pine/${path}`, {
    method, cache: "no-store",
    headers: data === undefined || isForm ? undefined : { "Content-Type": "application/json" },
    body: data === undefined ? undefined : isForm ? data : JSON.stringify(data)
  });
  if (!res.ok) {
    const messages: Record<number, string> = {
      400: "Проверьте заполненные поля.", 401: "Войдите в аккаунт.",
      403: "У вас нет доступа к этому действию.", 404: "Запись не найдена.",
      409: "Действие недоступно в текущем состоянии или запись уже существует."
    };
    if (res.status === 401 && !path.startsWith("auth/")) window.dispatchEvent(new Event("pine-session-expired"));
    throw new PineError(res.status, messages[res.status] ?? "Не удалось выполнить запрос к Pine.");
  }
  return (res.status === 204 ? undefined : await res.json()) as T;
}

export type PineProfile = { id: string; displayName: string; email: string; createdAt: string };
export type Page<T> = { items: T[]; total: number; covers?: Record<string, string> };
export type ListingRow = {
  id: string; sellerId: string; categoryId: string; title: string; description: string;
  price: number; currency: Money["currency"]; condition: ListingCondition; status: ListingStatus;
  location: string; createdAt: string; updatedAt: string;
};
export type ListingDetail = {
  listing: ListingRow; seller?: { displayName: string };
  images: { id: string; url: string; position: number }[];
};

export function mapPineListing(row: ListingRow, cover?: string): Listing {
  return {
    ...row, price: { amount: row.price, currency: row.currency },
    location: { city: row.location, label: row.location, region: "", country: "" },
    images: cover ? [{ id: cover, url: `/api/pine/${cover.replace(/^\/api\//, "")}`, alt: row.title, position: 0 }] : [],
    attributes: [], viewsCount: 0
  };
}

export async function pineCategories(): Promise<Category[]> {
  return (await pine<Omit<Category, "icon">[]>("categories")).map(c => ({ ...c, icon: "package" }));
}

export async function pineListing(id: string) {
  const data = await pine<ListingDetail>(`listings/${id}`);
  const listing = mapPineListing(data.listing);
  listing.images = data.images.map(x => ({
    ...x, url: `/api/pine/${x.url.replace(/^\/api\//, "")}`, alt: listing.title
  }));
  return { listing, seller: data.seller };
}

export async function uploadPine(path: string, file: File) {
  const form = new FormData();
  form.append("file", file);
  return pine<{ id: string }>(path, "POST", form);
}
