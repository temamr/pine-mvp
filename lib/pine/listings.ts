import { mapPineListing, PineError, pine, pineListing, uploadPine, type ListingRow, type Page, type PineProfile } from "./api";
import type { SupabaseListingDraft, ListingDetailsData } from "@/features/listings/lib/supabase-listings";

export async function pineCatalog(params: URLSearchParams) {
  const [result, favorites] = await Promise.all([
    pine<Page<ListingRow>>(`listings?${params}`), pineFavorites()
  ]);
  const favoriteIds = new Set(favorites.map(item => item.id));
  const listings = result.items.map(item => ({
    ...mapPineListing(item, result.covers?.[item.id]), isFavorite: favoriteIds.has(item.id)
  }));
  return { listings, total: result.total };
}

export async function pineFavorites() {
  const items = [];
  for (let page = 1; ; page++) {
    try {
      const result = await pine<Page<ListingRow>>(`favorites?page=${page}&pageSize=50`);
      items.push(...result.items.map(item => ({ ...mapPineListing(item, result.covers?.[item.id]), isFavorite: true })));
      if (page * 50 >= result.total || !result.items.length) return items;
    } catch (error) {
      if (error instanceof Error && "status" in error && error.status === 401) return items;
      throw error;
    }
  }
}

export async function pineDetails(id: string): Promise<ListingDetailsData> {
  const [{ listing, seller }, viewer, favorites] = await Promise.all([
    pineListing(id), pine<PineProfile>("profile").catch(() => null), pineFavorites()
  ]);
  const isFavorite = favorites.some(item => item.id === id);
  return {
    userId: viewer?.id ?? null, listing: { ...listing, isFavorite }, similar: [], isFavorite, favoriteCount: 0,
    seller: seller ? {
      id: listing.sellerId, displayName: seller.displayName, role: "seller", verificationStatus: "none",
      rating: 0, reviewsCount: 0, completedDealsCount: 0, createdAt: listing.createdAt
    } : null
  };
}

export async function savePineListing(input: SupabaseListingDraft, onCreated: (id: string) => void, uploaded: Set<File>) {
  const payload = {
    categoryId: input.categoryId, title: input.title, description: input.description,
    price: input.price, condition: input.condition, location: input.locationLabel
  };
  let id = input.listingId;
  if (id) await pine(`listings/${id}`, "PUT", payload);
  else {
    id = (await pine<ListingRow>("listings", "POST", payload)).id;
    onCreated?.(id);
  }
  for (const file of input.imageFiles) {
    if (file && !uploaded.has(file)) {
      await uploadPine(`listings/${id}/images`, file);
      uploaded.add(file);
    }
  }
  if (input.submitToModeration) await pine(`listings/${id}/publish`, "POST");
  return (await pineListing(id)).listing;
}

export async function togglePineFavorite(id: string, wasFavorite: boolean) {
  try {
    await pine(`favorites/${id}`, wasFavorite ? "DELETE" : "PUT");
    return { requiresAuth: false, isFavorite: !wasFavorite, favoriteCount: 0 };
  } catch (error) {
    if (error instanceof PineError && error.status === 401) {
      return { requiresAuth: true, isFavorite: false, favoriteCount: 0 };
    }
    throw error;
  }
}
