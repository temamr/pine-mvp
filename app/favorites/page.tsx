import { PineAccountListings } from "@/features/pine/account";
import { pineEnabled } from "@/lib/pine/mode";
import { FavoritesScreen } from "@/features/favorites/favorites-screen";
import { SupabaseFavoritesScreen } from "@/features/favorites/supabase-favorites-screen";
import { isSupabaseConfigured } from "@/lib/supabase/env";

export default function FavoritesPage() {
  if (pineEnabled) return <PineAccountListings mine={false} />;
  if (isSupabaseConfigured()) {
    return <SupabaseFavoritesScreen />;
  }

  return <FavoritesScreen />;
}
