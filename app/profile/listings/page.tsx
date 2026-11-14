import { PineAccountListings } from "@/features/pine/account";
import { pineEnabled } from "@/lib/pine/mode";
import { MyListingsScreen } from "@/features/profile/my-listings-screen";
import { SupabaseMyListingsScreen } from "@/features/profile/supabase-my-listings-screen";
import { isSupabaseConfigured } from "@/lib/supabase/env";

export default function MyListingsPage() {
  if (pineEnabled) return <PineAccountListings mine />;
  if (isSupabaseConfigured()) {
    return <SupabaseMyListingsScreen />;
  }

  return <MyListingsScreen />;
}
