import { NotificationsScreen } from "@/features/notifications/notifications-screen";
import { SupabaseNotificationsScreen } from "@/features/notifications/supabase-notifications-screen";
import { pineEnabled } from "@/lib/pine/mode";
import { isSupabaseConfigured } from "@/lib/supabase/env";

export default function NotificationsPage() {
  if (pineEnabled || isSupabaseConfigured()) {
    return <SupabaseNotificationsScreen />;
  }

  return <NotificationsScreen />;
}
