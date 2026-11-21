import {
  LayoutDashboard, Users, UserRound, UsersRound, MailPlus, ShieldCheck, KeyRound, Grid3x3, MonitorSmartphone, ScrollText, ShieldAlert,
  Settings, SlidersHorizontal, Fingerprint, BarChart3, Mail, KeySquare, ClipboardCheck, Building2, UserX, Boxes, Package, PackagePlus, ScanLine, Wrench, CalendarClock, Landmark, TrendingDown, FileBarChart, Store, Cpu, Tags, LineChart, Plug, Scale, MapPin, Wallet, FileClock, PackageOpen, Fuel, Car, Database, type LucideIcon } from "lucide-react";

export type NavLeaf = { label: string; href: string; icon: LucideIcon; perm?: string };
export type NavGroup = { title: string; icon: LucideIcon; children: (NavLeaf | NavGroup)[] };
export type NavNode = NavLeaf | NavGroup;
export const isGroup = (n: NavNode): n is NavGroup => "children" in n;

/** Add User is intentionally NOT here: it is the primary action on All Users (NAV-U1). */
export const nav: NavNode[] = [
  { label: "Dashboard", href: "/dashboard", icon: LayoutDashboard },
  // Day-to-day work first; vehicles and consumables have their own place; master data (set up once, by admins) sits after Finance.
  { title: "Assets", icon: Boxes, children: [
    { label: "Asset Register", href: "/assets", icon: Package, perm: "assets.read" },
    { label: "Stocktakes", href: "/assets/stocktakes", icon: ScanLine, perm: "stocktake.read" },
    { label: "Analytics", href: "/assets/analytics", icon: LineChart, perm: "assets.read" },
    { label: "Reports", href: "/reports", icon: FileBarChart, perm: "asset_reports.read" },
  ] },
  { title: "Vehicles", icon: Car, children: [
    { label: "Documents & Renewals", href: "/assets/renewals", icon: FileClock, perm: "assets.read" },
    { label: "Fuel Log", href: "/assets/fuel", icon: Fuel, perm: "assets.read" },
  ] },
  { label: "Stock", href: "/stock", icon: PackageOpen, perm: "assets.read" },
  { title: "Maintenance", icon: Wrench, children: [
    { label: "Work Orders", href: "/maintenance", icon: Wrench, perm: "maintenance.read" },
    { label: "Schedules", href: "/maintenance/schedules", icon: CalendarClock, perm: "maintenance.read" },
    { label: "Analytics", href: "/maintenance/analytics", icon: LineChart, perm: "maintenance.read" },
  ] },
  { title: "Finance", icon: Landmark, children: [
    { label: "Depreciation", href: "/finance/depreciation", icon: TrendingDown, perm: "finance.read" },
    { label: "Fiscal depreciation", href: "/finance/fiscal", icon: Scale, perm: "finance.read" },
    { label: "Disposals", href: "/finance/disposals", icon: Landmark, perm: "finance.read" },
    { label: "Analytics", href: "/finance/analytics", icon: LineChart, perm: "finance.read" },
  ] },
  { title: "Master Data", icon: Database, children: [
    { label: "Categories", href: "/assets/categories", icon: Tags, perm: "asset_master.read" },
    { label: "Models", href: "/assets/models", icon: Cpu, perm: "asset_master.read" },
    { label: "Vendors", href: "/assets/vendors", icon: Store, perm: "asset_master.read" },
    { label: "Locations", href: "/assets/locations", icon: MapPin, perm: "asset_master.read" },
    { label: "Cost Centers", href: "/assets/cost-centers", icon: Wallet, perm: "asset_master.read" },
  ] },
  { title: "Identity & Access", icon: Fingerprint, children: [
    { title: "Users", icon: Users, children: [
      { label: "Overview", href: "/users", icon: BarChart3, perm: "users.read" },
      { label: "All Users", href: "/users/all", icon: UsersRound, perm: "users.read" },
      { label: "Invitations", href: "/users/invitations", icon: MailPlus, perm: "invitations.read" },
    ] },
    { title: "Roles & Permissions", icon: ShieldCheck, children: [
      { label: "Roles", href: "/roles", icon: ShieldCheck, perm: "roles.read" },
      { label: "Permissions", href: "/permissions", icon: KeyRound, perm: "permissions.read" },
      { label: "Access Matrix", href: "/access-matrix", icon: Grid3x3, perm: "permissions.read" },
    ] },
    { label: "Access Requests", href: "/access-requests", icon: KeySquare },
    { label: "Access Reviews", href: "/access-reviews", icon: ClipboardCheck, perm: "users.assign_role" },
    { label: "Account Closures", href: "/account-closures", icon: UserX, perm: "users.suspend" },
    { label: "Sessions & Devices", href: "/sessions", icon: MonitorSmartphone },
  ] },
  { title: "Monitoring", icon: ScrollText, children: [
    { label: "Audit Logs", href: "/audit", icon: ScrollText, perm: "audit.read" },
    { label: "Security Events", href: "/security-events", icon: ShieldAlert, perm: "security.read" },
  ] },
  { title: "Personal", icon: UserRound, children: [
    { label: "My Profile", href: "/profile", icon: UserRound },
    { label: "My Assets", href: "/my-assets", icon: Package },
    { label: "Asset Requests", href: "/asset-requests", icon: PackagePlus },
    { label: "Settings", href: "/settings", icon: Settings },
  ] },
  { title: "Administration", icon: SlidersHorizontal, children: [
    { label: "System Settings", href: "/admin/settings", icon: SlidersHorizontal, perm: "settings.system" },
    { label: "Security Policy", href: "/admin/security-policy", icon: ShieldCheck, perm: "settings.tenant" },
    { label: "Email Delivery", href: "/admin/email", icon: Mail, perm: "settings.manage" },
    { label: "Integrations", href: "/admin/integrations", icon: Plug, perm: "integrations.manage" },
    { label: "Tenants", href: "/admin/tenants", icon: Building2, perm: "tenants.manage" },
  ] },
];

/** Filter by permission; drop groups that end up empty. */
export function visibleNav(nodes: NavNode[], can: (p: string) => boolean): NavNode[] {
  return nodes.flatMap((n): NavNode[] => {
    if (!isGroup(n)) return !n.perm || can(n.perm) ? [n] : [];
    const kids = visibleNav(n.children, can);
    return kids.length ? [{ ...n, children: kids }] : [];
  });
}
export function leaves(nodes: NavNode[]): NavLeaf[] { return nodes.flatMap((n) => (isGroup(n) ? leaves(n.children) : [n])); }
/**
 * The groups to open for a page: those around the most specific menu item the page belongs to, looked for across the whole menu (so /assets/fuel
 * opens Vehicles, not Assets because it starts with /assets). Null when no item matches.
 */
export function activeTrail(nodes: NavNode[], path: string): string[] | null {
  const best = leaves(nodes).filter((l) => path === l.href || (l.href !== "/dashboard" && path.startsWith(l.href + "/"))).sort((a, b) => b.href.length - a.href.length)[0];
  return best ? trailTo(nodes, best.href) : null;
}
function trailTo(nodes: NavNode[], href: string, trail: string[] = []): string[] | null {
  for (const n of nodes) {
    if (isGroup(n)) { const r = trailTo(n.children, href, [...trail, n.title]); if (r) return r; }
    else if (n.href === href) return trail;
  }
  return null;
}
