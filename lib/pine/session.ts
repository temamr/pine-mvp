"use client";

import { useEffect, useState } from "react";
import { pine, type PineProfile } from "./api";
import { pineEnabled } from "./mode";

export function usePineProfile() {
  const [profile, setProfile] = useState<PineProfile | null>(null);
  const [loading, setLoading] = useState(pineEnabled);
  useEffect(() => {
    if (!pineEnabled) return;
    let active = true;
    const refresh = () => pine<PineProfile>("profile")
      .then(value => { if (active) setProfile(value); })
      .catch(() => { if (active) setProfile(null); })
      .finally(() => { if (active) setLoading(false); });
    void refresh();
    window.addEventListener("pine-profile-updated", refresh);
    const expire = () => setProfile(null);
    window.addEventListener("pine-session-expired", expire);
    return () => {
      active = false;
      window.removeEventListener("pine-profile-updated", refresh);
      window.removeEventListener("pine-session-expired", expire);
    };
  }, []);
  return { profile, setProfile, loading };
}
