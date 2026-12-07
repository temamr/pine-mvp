"use client";

import Link from "next/link";
import { useEffect, useState, type FormEvent } from "react";
import { Avatar, AvatarFallback } from "@/components/ui/avatar";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { ListingCard } from "@/features/listings/components/listing-card";
import type { Listing } from "@/lib/domain";
import { mapPineListing, pine, type ListingRow, type Page } from "@/lib/pine/api";
import { usePineProfile } from "@/lib/pine/session";

export function PineProfileScreen() {
  const { profile, setProfile, loading } = usePineProfile();
  const [status, setStatus] = useState("");
  const [saving, setSaving] = useState(false);
  const [tab, setTab] = useState("account");

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!profile) return;
    const displayName = String(new FormData(event.currentTarget).get("displayName")).trim();
    setSaving(true);
    setStatus("");
    try {
      await pine("profile", "PUT", { displayName });
      setProfile({ ...profile, displayName });
      window.dispatchEvent(new Event("pine-profile-updated"));
      setStatus("Профиль сохранён.");
    } catch (error) {
      setStatus((error as Error).message);
    } finally {
      setSaving(false);
    }
  }

  if (!profile) {
    return <Card><CardHeader><CardTitle>Профиль</CardTitle></CardHeader><CardContent>
      {loading ? "Загрузка профиля…" : <Link href="/auth/sign-in?redirectTo=/profile">Войти в аккаунт</Link>}
    </CardContent></Card>;
  }

  return (
    <div className="grid gap-6">
      <Card className="bg-card/94">
        <CardContent className="grid gap-5 p-5 md:grid-cols-[auto_1fr_auto] md:items-center">
          <Avatar className="h-24 w-24">
            <AvatarFallback>{profile.displayName.slice(0, 2)}</AvatarFallback>
          </Avatar>
          <div>
            <h1 className="text-3xl font-bold">{profile.displayName}</h1>
            <p className="mt-2 text-sm text-muted-foreground">{profile.email}</p>
          </div>
          <div className="flex flex-wrap gap-2">
            <Button asChild variant="outline"><Link href="/profile/listings">Мои объявления</Link></Button>
            <Button onClick={() => setTab("settings")}>Редактировать</Button>
          </div>
        </CardContent>
      </Card>
      <Tabs value={tab} onValueChange={setTab}>
        <TabsList className="flex h-auto flex-wrap justify-start">
          <TabsTrigger value="account">Аккаунт</TabsTrigger>
          <TabsTrigger value="security">Безопасность</TabsTrigger>
          <TabsTrigger value="reviews">Отзывы</TabsTrigger>
          <TabsTrigger value="settings">Настройки</TabsTrigger>
        </TabsList>
        <TabsContent value="account">
          <Card className="bg-card/94">
            <CardContent className="grid gap-3 p-5 text-sm">
              <div className="flex justify-between gap-4"><span className="text-muted-foreground">ID пользователя</span><span className="break-all font-medium">{profile.id}</span></div>
              <div className="flex justify-between gap-4"><span className="text-muted-foreground">Email</span><span className="break-all font-medium">{profile.email}</span></div>
              <div className="flex justify-between gap-4"><span className="text-muted-foreground">Дата регистрации</span><span className="font-medium">{new Date(profile.createdAt).toLocaleDateString("ru-RU")}</span></div>
            </CardContent>
          </Card>
        </TabsContent>
        <TabsContent value="security">
          <Card className="bg-card/94"><CardContent className="p-5 text-sm text-muted-foreground">Смена пароля пока недоступна.</CardContent></Card>
        </TabsContent>
        <TabsContent value="reviews">
          <Card className="bg-card/94"><CardContent className="p-5 text-sm text-muted-foreground">Отзывы пока недоступны.</CardContent></Card>
        </TabsContent>
        <TabsContent value="settings">
          <Card className="bg-card/94">
            <CardHeader><CardTitle>Редактировать профиль</CardTitle></CardHeader>
            <CardContent>
              <form className="grid max-w-md gap-4" onSubmit={save}>
                <label className="grid gap-2">Имя
                  <Input name="displayName" defaultValue={profile.displayName} required minLength={2} maxLength={60} />
                </label>
                <div><Button disabled={saving}>Сохранить профиль</Button></div>
                {status && <p role="status">{status}</p>}
              </form>
            </CardContent>
          </Card>
        </TabsContent>
      </Tabs>
    </div>
  );
}

export function PineAccountListings({ mine }: { mine: boolean }) {
  const [listings, setListings] = useState<Listing[]>([]);
  const [page, setPage] = useState(1);
  const [total, setTotal] = useState(0);
  const [revision, setRevision] = useState(0);
  const [busy, setBusy] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const path = mine ? "listings?mine=true&" : "favorites?";

  useEffect(() => {
    let active = true;
    setLoading(true);
    setError("");
    pine<Page<ListingRow>>(`${path}page=${page}&pageSize=20`).then(result => {
      if (!active) return;
      if (page > 1 && result.items.length === 0) {
        setPage(page - 1);
        return;
      }
      setTotal(result.total);
      setListings(result.items.map(row => ({ ...mapPineListing(row, result.covers?.[row.id]), isFavorite: !mine })));
    }).catch(cause => { if (active) setError(cause.message); })
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [mine, page, path, revision]);

  async function mutate(path: string, method: string) {
    setBusy(true);
    setError("");
    try {
      await pine(path, method);
      setRevision(value => value + 1);
    } catch (cause) {
      setError((cause as Error).message);
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="grid gap-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h1 className="text-2xl font-semibold">{mine ? "Мои объявления" : "Избранное"}</h1>
        {mine && <Button asChild><Link href="/sell">Создать объявление</Link></Button>}
      </div>
      {error && <p role="alert">{error}</p>}
      {loading ? <p>Загрузка…</p> : !listings.length ? <p>Объявлений пока нет.</p> : (
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          {listings.map(listing => (
            <div key={listing.id} className="grid content-start gap-2">
              <ListingCard listing={listing} onFavoriteClick={!mine && !busy ? id => void mutate(`favorites/${id}`, "DELETE") : undefined} />
              {mine && (listing.status === "draft" || listing.status === "published") && (
                <div className="flex flex-wrap gap-2">
                  <Button asChild variant="outline" size="sm"><Link href={`/sell?edit=${listing.id}`}>Редактировать</Link></Button>
                  {listing.status === "draft" && (
                    <Button size="sm" disabled={busy} onClick={() => void mutate(`listings/${listing.id}/publish`, "POST")}>Опубликовать</Button>
                  )}
                  <Button variant="outline" size="sm" disabled={busy} onClick={() => {
                    if (window.confirm("Удалить объявление?")) void mutate(`listings/${listing.id}`, "DELETE");
                  }}>Удалить</Button>
                </div>
              )}
            </div>
          ))}
        </div>
      )}
      {total > 20 && <div className="flex gap-2">
        <Button variant="outline" disabled={loading || page === 1} onClick={() => setPage(page - 1)}>Назад</Button>
        <Button variant="outline" disabled={loading || page * 20 >= total} onClick={() => setPage(page + 1)}>Далее</Button>
      </div>}
    </section>
  );
}
