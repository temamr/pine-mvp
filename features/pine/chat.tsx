"use client";

import Image from "next/image";
import Link from "next/link";
import { useEffect, useState, type FormEvent } from "react";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { PineError, pine, pineListing, uploadPine } from "@/lib/pine/api";
import { usePineProfile } from "@/lib/pine/session";

type Conversation = { id: string; listingId: string; buyerId: string };
type Thread = Conversation & { title: string; status?: string };
type Message = { id: string; senderId: string; text: string | null; hasImage: boolean; createdAt: string };
type Offer = { id: string; senderId: string; amount: number; currency: string; status: string };
const offerLabels: Record<string, string> = {
  open: "Ожидает ответа", countered: "Отправлена встречная цена", accepted: "Принято · товар зарезервирован", declined: "Отклонено"
};

export function PineChatScreen({ id }: { id?: string }) {
  const { profile } = usePineProfile();
  const [threads, setThreads] = useState<Thread[]>([]);
  const [error, setError] = useState("");
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    let active = true;
    async function load() {
      const rows: Conversation[] = [];
      for (let page = 1; ; page++) {
        const batch = await pine<Conversation[]>(`conversations?page=${page}&pageSize=50`);
        rows.push(...batch);
        if (batch.length < 50 || !active) break;
      }
      if (!active) return;
      const items = await Promise.all(rows.map(async row => {
        try {
          const { listing } = await pineListing(row.listingId);
          return { ...row, title: listing.title, status: listing.status };
        } catch (cause) {
          if (cause instanceof PineError && cause.status === 404) return { ...row, title: "Объявление недоступно" };
          throw cause;
        }
      }));
      if (active) setThreads(items);
    }
    load().catch(cause => { if (active) setError(cause.message); })
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [id]);

  const selected = threads.find(item => item.id === id);
  return (
    <div className="grid items-start gap-4 md:grid-cols-[minmax(12rem,1fr)_3fr]">
      <Card>
        <CardHeader><CardTitle>Чаты</CardTitle></CardHeader>
        <CardContent className="grid gap-2">
          {loading && <p>Загрузка…</p>}
          {error && <p role="alert">{error}</p>}
          {!loading && !threads.length && <p>Диалогов пока нет.</p>}
          {threads.map(item => (
            <Button key={item.id} asChild variant={item.id === id ? "secondary" : "ghost"} className="justify-start">
              <Link href={`/chat/${item.id}`}><span className="truncate">{item.title}</span></Link>
            </Button>
          ))}
        </CardContent>
      </Card>
      {selected ? (
        <Card>
          <CardHeader className="flex flex-row flex-wrap items-center justify-between gap-2">
            <CardTitle><Link href={`/listings/${selected.listingId}`}>{selected.title}</Link></CardTitle>
          </CardHeader>
          {profile && <ThreadPanel key={selected.id} thread={selected} viewerId={profile.id} />}
        </Card>
      ) : <p className="p-4">{id && !loading ? "Диалог недоступен." : "Выберите диалог."}</p>}
    </div>
  );
}

function ThreadPanel({ thread, viewerId }: { thread: Thread; viewerId: string }) {
  const path = `conversations/${thread.id}`;
  const [messages, setMessages] = useState<Message[]>([]);
  const [offers, setOffers] = useState<Offer[]>([]);
  const [messageLimit, setMessageLimit] = useState(20);
  const [hasOlder, setHasOlder] = useState(false);
  const [text, setText] = useState("");
  const [amount, setAmount] = useState("");
  const [busy, setBusy] = useState(false);
  const [loadError, setLoadError] = useState("");
  const [actionError, setActionError] = useState("");
  const [revision, setRevision] = useState(0);

  useEffect(() => {
    let active = true;
    let timer: ReturnType<typeof setTimeout>;
    async function poll() {
      try {
        const pageCount = messageLimit / 20;
        const [pages, nextOffers] = await Promise.all([
          Promise.all(Array.from({ length: pageCount }, (_, index) =>
            pine<Message[]>(`${path}/messages?page=${index + 1}&pageSize=20`))),
          pine<Offer[]>(`${path}/offers`)
        ]);
        if (!active) return;
        setMessages(Array.from(new Map(pages.flat().map(item => [item.id, item])).values()).reverse());
        setHasOlder(pages[pageCount - 1].length === 20);
        setOffers(nextOffers);
        setLoadError("");
      } catch (cause) {
        if (active) setLoadError((cause as Error).message);
      }
      if (active) timer = setTimeout(() => void poll(), 2500);
    }
    void poll();
    return () => { active = false; clearTimeout(timer); };
  }, [messageLimit, path, revision]);

  async function act(action: () => Promise<unknown>, after?: () => void) {
    setBusy(true);
    setActionError("");
    try {
      await action();
      after?.();
      setRevision(value => value + 1);
    } catch (cause) {
      setActionError((cause as Error).message);
    } finally {
      setBusy(false);
    }
  }

  function send(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (text.trim()) void act(() => pine(`${path}/messages`, "POST", { text: text.trim() }), () => setText(""));
  }

  const open = offers.find(offer => offer.status === "open");
  const accepted = offers.some(offer => offer.status === "accepted");
  const counter = open && open.senderId !== viewerId;
  const canPropose = !open && !accepted && thread.status === "published" && viewerId === thread.buyerId;

  return (
    <CardContent className="grid gap-4">
      {loadError && <p role="alert">{loadError}</p>}
      {actionError && <p role="alert">{actionError}</p>}
      <div className="grid max-h-[55vh] gap-2 overflow-y-auto rounded-lg bg-muted p-3">
        {hasOlder && <Button type="button" variant="ghost" onClick={() => setMessageLimit(value => value + 20)}>Более ранние сообщения</Button>}
        {messages.length === 0 && <p>Сообщений пока нет.</p>}
        {messages.map(item => (
          <div key={item.id} className={`max-w-[85%] rounded-lg bg-background p-3 ${item.senderId === viewerId ? "ml-auto" : "mr-auto"}`}>
            {item.text && <p className="whitespace-pre-wrap break-words">{item.text}</p>}
            {item.hasImage && <Image unoptimized src={`/api/pine/${path}/images/${item.id}`} alt="Вложение" width={320} height={240} className="max-h-60 w-auto max-w-full object-contain" />}
            <time className="text-xs text-muted-foreground" dateTime={item.createdAt}>{new Date(item.createdAt).toLocaleString("ru-RU")}</time>
          </div>
        ))}
      </div>
      <form className="flex gap-2" onSubmit={send}>
        <Input aria-label="Сообщение" value={text} onChange={event => setText(event.target.value)} required maxLength={2000} />
        <Button disabled={busy || !text.trim()}>Отправить</Button>
      </form>
      <label className="grid gap-2 text-sm">Прикрепить фото
        <input type="file" accept="image/jpeg,image/png,image/webp" disabled={busy} onChange={event => {
          const file = event.target.files?.[0];
          event.target.value = "";
          if (file) void act(() => uploadPine(`${path}/images`, file));
        }} />
      </label>
      {(offers.length > 0 || canPropose) && <section className="grid gap-2 border-t pt-4">
        <h2 className="font-semibold">Предложения цены</h2>
        {offers.map(offer => (
          <div key={offer.id} className="flex flex-wrap items-center gap-2 text-sm">
            <span>{offer.senderId === viewerId ? "Вы" : "Собеседник"} · {offer.amount} {offer.currency} · {offerLabels[offer.status] ?? offer.status}</span>
            {offer.id === open?.id && counter && <>
              <Button size="sm" disabled={busy} onClick={() => void act(() => pine(`${path}/offers/${offer.id}/accept`, "POST"))}>Принять</Button>
              <Button size="sm" variant="outline" disabled={busy} onClick={() => void act(() => pine(`${path}/offers/${offer.id}/decline`, "POST"))}>Отклонить</Button>
            </>}
          </div>
        ))}
        {(counter || canPropose) && <form className="flex gap-2" onSubmit={event => {
          event.preventDefault();
          const endpoint = counter ? `${path}/offers/${open.id}/counter` : `${path}/offers`;
          void act(() => pine(endpoint, "POST", { amount: Number(amount) }), () => setAmount(""));
        }}>
          <Input aria-label="Цена предложения" type="number" min="0.01" max="100000000" step="0.01" required value={amount} onChange={event => setAmount(event.target.value)} />
          <Button disabled={busy}>{counter ? "Встречная цена" : "Предложить цену"}</Button>
        </form>}
      </section>}
    </CardContent>
  );
}
