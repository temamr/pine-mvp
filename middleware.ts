import { NextResponse } from "next/server";
import { pineEnabled } from "@/lib/pine/mode";
import type { NextRequest } from "next/server";
import { updateSession } from "@/lib/supabase/middleware";

export async function middleware(request: NextRequest) {
  if (pineEnabled) {
    const path = request.nextUrl.pathname;
    if (/^\/(sell|profile|chat|favorites)(\/|$)/.test(path) && !request.cookies.has("pine_session")) {
      const url = new URL("/auth/sign-in", request.url);
      url.searchParams.set("redirectTo", path + request.nextUrl.search);
      return NextResponse.redirect(url);
    }
    if (/^\/(analytics|moderation|notifications|deals|onboarding|auth\/phone|users)(\/|$)/.test(path)) {
      return NextResponse.redirect(new URL(path === "/onboarding" ? "/profile" : "/", request.url));
    }
    return NextResponse.next();
  }
  return updateSession(request);
}

export const config = {
  matcher: [
    "/((?!_next/static|_next/image|favicon.ico|.*\\.(?:svg|png|jpg|jpeg|gif|webp)$).*)"
  ]
};
