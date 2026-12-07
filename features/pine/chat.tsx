"use client";

import Image from "next/image";
import Link from "next/link";
import { useEffect, useRef, useState, type FormEvent } from "react";
import { HandCoins, ImagePlus, MessageSquare, Send } from "lucide-react";
import { Avatar, AvatarFallback } from "@/components/ui/avatar";
import { Badge } from "@/components/ui/badge";
import type { Listing, Money } from "@/lib/domain";
import { STATUS_TONE } from "@/lib/theme";
import { formatMoney, formatRelativeDate } from "@/lib/utils/format";
import { listingStatusLabel } from "@/lib/utils/labels";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { PineError, pine, pineListing, uploadPine } from "@/lib/pine/api";
import { usePineProfile } from "@/lib/pine/session";

type Conversation = { id: string; listingId: string; buyerId: string; createdAt: string; counterpartName?: string };
type Thread = Conversation & { title: string; listing?: Listing };
type Message = { id: string; senderId: string; text: string | null; hasImage: boolean; createdAt: string };
type Offer = { id: string; senderId: string; amount: number; currency: Money["currency"]; status: string };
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
          return { ...row, title: listing.title, listing };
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
    <div className="grid min-w-0 gap-4 lg:grid-cols-[15rem_minmax(0,1fr)] xl:grid-cols-[16rem_minmax(0,1fr)]">
      <Card className="min-w-0 overflow-hidden bg-card/94">
        <CardHeader><CardTitle className="flex items-center gap-2"><MessageSquare className="h-5 w-5 text-primary" /> Диалоги</CardTitle></CardHeader>
        <CardContent className="flex gap-3 overflow-x-auto p-4 pt-0 lg:grid lg:max-h-[65vh] lg:overflow-y-auto">
          {loading && <p>Загрузка…</p>}
          {error && <p role="alert">{error}</p>}
          {!loading && !threads.length && <p>Диалогов пока нет.</p>}
          {threads.map(item => (
            <Link key={item.id} href={`/chat/${item.id}`} aria-current={item.id === id ? "page" : undefined}
              className={`w-64 shrink-0 rounded-lg border p-3 transition hover:bg-muted lg:w-auto ${item.id === id ? "border-primary bg-primary/10" : "bg-background"}`}>
              <span className="line-clamp-1 font-semibold">{item.title}</span>
              {item.counterpartName && <span className="block truncate text-sm text-muted-foreground">{item.counterpartName}</span>}
              <span className="block text-xs text-muted-foreground">{formatRelativeDate(item.createdAt)}</span>
            </Link>
          ))}
        </CardContent>
      </Card>
      {selected && profile ? (
        <ThreadPanel key={selected.id} thread={selected} viewerId={profile.id} viewerName={profile.displayName} />
      ) : <Card className="bg-card/94"><CardContent className="p-5 text-muted-foreground">
        {loading ? "Загрузка диалога…" : id && !selected ? "Диалог недоступен." : "Выберите диалог."}
      </CardContent></Card>}
    </div>
  );
}

function ThreadPanel({ thread, viewerId, viewerName }: { thread: Thread; viewerId: string; viewerName: string }) {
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
  const photoInput = useRef<HTMLInputElement>(null);
  const messageArea = useRef<HTMLDivElement>(null);
  const followMessages = useRef(true);
  const newest = messages.at(-1)?.id;
  useEffect(() => {
    if (followMessages.current && messageArea.current) messageArea.current.scrollTop = messageArea.current.scrollHeight;
  }, [newest]);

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
    if (!busy && text.trim()) void act(() => pine(`${path}/messages`, "POST", { text: text.trim() }), () => setText(""));
  }

  const open = offers.find(offer => offer.status === "open");
  const accepted = offers.some(offer => offer.status === "accepted");
  const counter = open && open.senderId !== viewerId;
  const canPropose = !open && !accepted && thread.listing?.status === "published" && viewerId === thread.buyerId;

  const listing = thread.listing;
  const status = accepted ? "reserved" : listing?.status;
  const cover = listing?.images[0];
  const counterpart = thread.counterpartName ?? "Собеседник";
  return (
    <section className="grid min-w-0 content-start gap-4">
      <Card className="min-w-0 overflow-hidden bg-card/94">
        <CardContent className="grid grid-cols-[auto_minmax(0,1fr)] items-start gap-4 p-4">
          <div className="relative h-20 w-20 overflow-hidden rounded-lg bg-muted">
            {cover && <Image unoptimized src={cover.url} alt={cover.alt} fill className="object-cover object-top" sizes="80px" />}
          </div>
          <div className="min-w-0">
            <div className="flex flex-wrap items-center gap-2">
              {listing ? <Link href={`/listings/${listing.id}`} className="line-clamp-1 font-semibold hover:text-primary">{thread.title}</Link> : <span className="font-semibold">{thread.title}</span>}
              {status && <Badge variant={STATUS_TONE[status]}>{listingStatusLabel[status]}</Badge>}
            </div>
            {listing && <p className="mt-1 text-sm text-muted-foreground">{formatMoney(listing.price)}</p>}
            <div className="mt-3 flex items-center gap-3 text-sm">
              <Avatar className="h-9 w-9"><AvatarFallback>{counterpart.slice(0, 2)}</AvatarFallback></Avatar>
              <span className="font-medium">{counterpart}</span>
            </div>
          </div>
        </CardContent>
      </Card>
      {loadError && <p role="alert">{loadError}</p>}
      {actionError && <p role="alert">{actionError}</p>}
      <div className="grid min-w-0 gap-4 xl:grid-cols-[minmax(0,1fr)_17rem] 2xl:grid-cols-[minmax(0,1fr)_18rem]">
        <Card className="flex min-h-[26rem] min-w-0 flex-col overflow-hidden bg-card/94 lg:h-[max(28rem,calc(100dvh-20rem))]">
          <div ref={messageArea} onScroll={event => {
            const node = event.currentTarget;
            followMessages.current = node.scrollHeight - node.scrollTop - node.clientHeight < 80;
          }} className="max-h-[55vh] min-h-0 flex-1 space-y-3 overflow-y-auto p-4 lg:max-h-none">
            {hasOlder && <Button type="button" variant="ghost" onClick={() => setMessageLimit(value => value + 20)}>Более ранние сообщения</Button>}
            {messages.length === 0 && <p className="flex h-full items-center justify-center text-center text-sm text-muted-foreground">Напишите первое сообщение по этому объявлению.</p>}
            {messages.map(item => {
              const own = item.senderId === viewerId;
              const sender = own ? viewerName : counterpart;
              return (
                <div key={item.id} className={`flex items-end gap-2 ${own ? "justify-end" : ""}`}>
                  {!own && <Avatar className="h-6 w-6 shrink-0"><AvatarFallback>{sender.slice(0, 2)}</AvatarFallback></Avatar>}
                  <div className={`max-w-[85%] rounded-lg border px-3 py-2 ${own ? "border-primary/20 bg-primary/10" : "bg-background"}`}>
                    {!own && <p className="text-xs font-semibold text-muted-foreground">{sender}</p>}
                    {item.text && <p className="whitespace-pre-wrap break-words text-sm">{item.text}</p>}
                    {item.hasImage && <Image unoptimized src={`/api/pine/${path}/images/${item.id}`} alt="Вложение" width={320} height={240} className="mt-1 max-h-60 w-auto max-w-full rounded-md object-contain" />}
                    <time className="text-xs text-muted-foreground" dateTime={item.createdAt}>{new Date(item.createdAt).toLocaleTimeString("ru-RU", { hour: "2-digit", minute: "2-digit" })}</time>
                  </div>
                </div>
              );
            })}
          </div>
          <form className="grid shrink-0 grid-cols-[auto_minmax(0,1fr)] gap-2 border-t p-3 sm:grid-cols-[auto_minmax(0,1fr)_auto] sm:p-4" onSubmit={send}>
            <input ref={photoInput} type="file" accept="image/jpeg,image/png,image/webp" className="hidden" disabled={busy} onChange={event => {
              const file = event.currentTarget.files?.[0];
              event.currentTarget.value = "";
              if (file) void act(() => uploadPine(`${path}/images`, file));
            }} />
            <Button type="button" variant="outline" size="icon" aria-label="Фото" disabled={busy} onClick={() => photoInput.current?.click()}><ImagePlus className="h-4 w-4" /></Button>
            <Input aria-label="Сообщение" placeholder="Напишите сообщение" value={text} onChange={event => setText(event.target.value)} required maxLength={2000} />
            <Button className="col-span-2 sm:col-span-1" disabled={busy || !text.trim()}><Send className="h-4 w-4" /> Отправить</Button>
          </form>
        </Card>
        <aside className="min-w-0">
          <Card className="bg-card/94">
            <CardHeader><CardTitle className="flex items-center gap-2"><HandCoins className="h-5 w-5 text-primary" /> Офферы</CardTitle></CardHeader>
            <CardContent className="grid gap-3">
              {(counter || canPropose) && <form className="grid gap-2" onSubmit={event => {
                event.preventDefault();
                const endpoint = counter ? `${path}/offers/${open.id}/counter` : `${path}/offers`;
                if (!busy) void act(() => pine(endpoint, "POST", { amount: Number(amount) }), () => setAmount(""));
              }}>
                <label className="grid gap-2 text-sm font-medium">Цена предложения
                  <Input type="number" min="0.01" max="100000000" step="0.01" required value={amount} onChange={event => setAmount(event.target.value)} />
                </label>
                <Button disabled={busy}>{counter ? "Отправить контр-оффер" : "Предложить цену"}</Button>
              </form>}
              {!offers.length && !canPropose && <p className="rounded-lg border border-dashed p-3 text-sm text-muted-foreground">Предложение покупателя появится здесь.</p>}
              {offers.map(offer => (
                <div key={offer.id} className="grid gap-2 rounded-lg border bg-background p-3 text-sm">
                  <p className="font-semibold">{formatMoney({ amount: offer.amount, currency: offer.currency })}</p>
                  <p className="text-muted-foreground">{offer.senderId === viewerId ? "Вы" : counterpart} · {offerLabels[offer.status] ?? offer.status}</p>
                  {offer.id === open?.id && counter && <div className="flex flex-wrap gap-2">
                    <Button size="sm" disabled={busy} onClick={() => void act(() => pine(`${path}/offers/${offer.id}/accept`, "POST"))}>Принять</Button>
                    <Button size="sm" variant="outline" disabled={busy} onClick={() => void act(() => pine(`${path}/offers/${offer.id}/decline`, "POST"))}>Отклонить</Button>
                  </div>}
                </div>
              ))}
            </CardContent>
          </Card>
        </aside>
      </div>
    </section>
  );
}
