/** Hand-written mirror of the .NET API DTOs (camelCase JSON). Keep in sync with api/src/AnnabaAsset.Application. */
export type Me = { id: string; email: string; name: string; roles: string[]; permissions: string[]; locked: boolean; mfaEnrolled: boolean; avatarVersion?: number | null; tenantName?: string; actingTenant?: string | null; isPlatform?: boolean; language?: "en" | "id" };
export type LoginResponse = { status: "ok" | "mfa_required" | "verify_email" | "suspended" | "deactivated" | "locked" | "mfa_enrollment_required" | "password_reset_required"; next: string | null; user: Me | null };
export type Paged<T> = { data: T[]; page: number; pageSize: number; total: number };
export type RoleRef = { id: string; key: string; name: string };
export type StatusCount = { key: string; count: number };

export type UserListItem = { id: string; name: string; email: string; status: string; locked: boolean; verified: boolean; roles: RoleRef[]; lastLoginAt: string | null; createdAt: string; mfaEnabled: boolean; avatarVersion?: number | null; manageable?: boolean };
export type UserDetail = UserListItem & { phone: string | null; department: string | null; jobTitle: string | null; effectivePermissions: string[]; activeSessions: number; version: number };
export type UserStats = { total: number; active: number; pending: number; suspended: number; deactivated: number; locked: number; pendingVerification: number; growthLast12Months: number[]; byStatus: StatusCount[]; byRole: StatusCount[]; recentRegistrations: UserListItem[] };
export type SessionInfo = { id: string; device: string; browser: string; ip: string | null; createdAt: string; lastActiveAt: string; expiresAt: string };
export type ActivityItem = { id: number; ts: string; action: string; actor: string | null; target: string; outcome: string };
export type BulkResult = { results: { id: string; ok: boolean; error: string | null }[] };

export type InvitationItem = { id: string; email: string; status: "pending" | "accepted" | "expired" | "revoked"; roles: RoleRef[]; invitedBy: string | null; createdAt: string; expiresAt: string; acceptedAt: string | null };
export type InvitationLookup = { state: "valid" | "expired" | "used" | "revoked" | "invalid"; email: string | null; roles: string[] | null };

export type RoleListItem = { id: string; key: string; name: string; description: string; isSystem: boolean; isProtected: boolean; archived: boolean; permissionCount: number; userCount: number; version: number; permissions: string[] };
export type RoleDetail = { id: string; key: string; name: string; description: string; isSystem: boolean; isProtected: boolean; archived: boolean; permissions: string[]; userCount: number; version: number; updatedAt: string };
export type RoleUser = { id: string; name: string; email: string; status: string };
export type PermissionItem = { key: string; module: string; description: string; critical: boolean; grantedTo: string[] };
export type MatrixView = { version: string; permissions: { key: string; module: string; description: string; critical: boolean }[]; roles: { id: string; key: string; name: string; isSystem: boolean; isProtected: boolean; permissions: string[] }[]; grantable: string[] };

export type MySession = { id: string; current: boolean; device: string; browser: string; ip: string | null; createdAt: string; lastActiveAt: string; expiresAt: string; locked: boolean; remember: boolean };
export type AllSession = { id: string; userId: string; userName: string; userEmail: string; device: string; browser: string; ip: string | null; createdAt: string; lastActiveAt: string; expiresAt: string; locked: boolean };
export type AuditItem = { id: number; ts: string; actorId: string | null; actor: string; action: string; targetType: string; targetId: string | null; outcome: string };
export type AuditDetail = AuditItem & { ip: string | null; userAgent: string | null; requestId: string | null; meta: Record<string, string> | null; diff: { Field: string; Before: string; After: string }[] | null };
export type SecurityEvent = { id: string; ts: string; type: string; severity: "low" | "medium" | "high"; userId: string | null; userName: string | null; detail: string; acknowledged: boolean; acknowledgedBy: string | null; acknowledgedAt: string | null };

export type AdminDashboard = {
  kpis: { totalUsers?: number; activeUsers?: number; suspendedUsers?: number; pendingInvitations?: number; totalRoles?: number; activeSessions?: number };
  userGrowth?: number[]; userStatus?: StatusCount[]; roleDistribution?: StatusCount[]; loginActivity?: { days: string[]; success: number[]; failed: number[] };
  recentRegistrations?: UserListItem[]; recentLogins?: { ts: string; actor: string; outcome: string }[]; recentRoleChanges?: { ts: string; action: string; target: string; actor: string }[];
  recentSecurityEvents?: SecurityEvent[]; pendingInvitations?: { id: string; email: string; roles: string[]; expiresAt: string }[]; quickActions: string[]; visible: string[];
};
export type UserDashboard = {
  name: string; email: string; status: string; emailVerified: boolean; lastLoginAt: string | null; roles: RoleRef[]; permissionCount: number; permissions: string[]; activeSessions: number;
  mfaEnabled: boolean; mfaPolicy: string; passwordChangedAt: string | null; profileCompletion: { percent: number; missing: string[] }; recentActivity: { ts: string; action: string; outcome: string }[]; quickLinks: string[];
};

export type Profile = { name: string; email: string; emailVerified: boolean; phone: string | null; department: string | null; jobTitle: string | null; hasAvatar: boolean; avatarVersion: number | null; mfaEnabled: boolean; completion: { percent: number; missing: string[] }; version: number };
export type Preferences = { language: "en" | "id"; timezone: string; notifyEmail: boolean; notifySecurity: boolean; notifyProduct: boolean; autoLockMinutes: number };
export type MfaStatus = { enrolled: boolean; confirmedAt: string | null; recoveryCodesRemaining: number; required: boolean };

export type SystemSettings = {
  registrationMode: "open" | "invitation-only"; passwordMinLength: number; requireBreachCheck: boolean; sessionIdleMinutes: number; sessionAbsoluteHours: number; rememberIdleDays: number; rememberAbsoluteDays: number;
  lockoutAttempts: number; lockoutMinutes: number; mfaPolicy: "off" | "optional" | "required"; invitationExpiryDays: number; auditRetentionDays: number; emailFrom: string; requireReauthForCritical: boolean;
  emailProvider: string; emailApiKeySet: boolean; emailApiKeySource: "database" | "configuration" | "none";
};
export type PublicSettings = { registrationOpen: boolean; passwordMinLength: number; mfaPolicy: string; emailEnabled: boolean; ssoEnabled: boolean; ssoName: string | null; defaultLanguage?: "en" | "id" };
export type EmailDelivery = { id: string; to: string; subject: string; status: "queued" | "sent" | "failed"; attempts: number; createdAt: string; sentAt: string | null; failedAt: string | null; nextAttemptAt: string | null; lastError: string | null };
export type EmailDeliveryPage = { summary: { provider: string; configured: boolean; queued: number; sent24h: number; failed7d: number }; data: EmailDelivery[]; page: number; pageSize: number; total: number };

export type ImportRowResult = { line: number; email: string; status: "ok" | "error"; message: string | null };
export type ImportUsersResult = { dryRun: boolean; total: number; created: number; failed: number; rows: ImportRowResult[] };

export type RequestableRole = { id: string; key: string; name: string; description: string; permissionCount: number };
export type AccessRequestItem = {
  id: string; requesterId: string; requesterName: string; requesterEmail: string; role: RoleRef; reason: string;
  status: "pending" | "approved" | "rejected" | "cancelled"; createdAt: string; decidedByName: string | null; decidedAt: string | null; decisionNote: string | null;
};

export type AccessReviewSummary = {
  id: string; name: string; status: "open" | "closed"; createdAt: string; dueAt: string; closedAt: string | null; createdByName: string | null;
  total: number; kept: number; revoked: number; pending: number; overdue: boolean;
};
export type ReviewSchedule = { enabled: boolean; everyDays: number; dueInDays: number; nextRunAt: string | null; lastRunAt: string | null };
export type AccessReviewItem = {
  id: string; userId: string; userName: string; userEmail: string; role: RoleRef; decision: "pending" | "keep" | "revoke";
  reviewerName: string | null; decidedAt: string | null; note: string | null;
};

export type TenantItem = { id: string; slug: string; name: string; status: "active" | "suspended"; isPlatform: boolean; users: number; createdAt: string };

export type TenantPolicyItem = { key: string; kind: "int" | "bool" | "enum"; strict: string; min: number; max: number; options: string[] | null; platform: number | boolean | string; own: number | boolean | string | null; effective: number | boolean | string };
export type TenantPolicy = { tenantName: string; items: TenantPolicyItem[] };

export type ClosureView = { id: string; status: "pending" | "approved" | "rejected" | "cancelled" | "completed"; reason: string; requestedAt: string; executeAfter: string | null; decisionNote: string | null };
export type ClosureItem = { id: string; userId: string; userName: string; userEmail: string; status: ClosureView["status"]; reason: string; requestedAt: string; decidedByName: string | null; decidedAt: string | null; decisionNote: string | null; executeAfter: string | null };

// ── Asset register (docs/asset-management/05-design-phase1.md §3) ──
export type CustomFieldDef = { key: string; label: string; type: "text" | "number" | "date" | "select" | "bool"; required: boolean; options?: string[] | null };
export type AssetCategory = { id: string; parentId: string | null; name: string; codePrefix: string; defaultUsefulLifeMonths: number | null; requiresMaintenance: boolean; customFields: CustomFieldDef[]; archived: boolean; version: number; assetCount: number };
export type AssetLocation = { id: string; parentId: string | null; code: string; name: string; type: string | null; archived: boolean; version: number; assetCount: number };
export type AssetCostCenter = { id: string; code: string; name: string; archived: boolean; version: number; assetCount: number };
export type AssetStatusKey = "InStock" | "InUse" | "InMaintenance" | "Retired" | string;
export type AssetListItem = {
  id: string; tag: string; name: string; categoryId: string; categoryName: string; serialNo: string | null; stage: string; status: AssetStatusKey;
  locationId: string | null; locationName: string | null; costCenterId: string | null; costCenterName: string | null; warrantyUntil: string | null; archived: boolean; createdAt: string;
  holderUserId?: string | null; holderName?: string | null; photoId?: string | null; parentAssetId?: string | null; childCount?: number;
};
export type AssetDetail = {
  id: string; tag: string; name: string; categoryId: string; categoryName: string; serialNo: string | null; stage: string; status: AssetStatusKey;
  locationId: string | null; locationName: string | null; costCenterId: string | null; costCenterName: string | null; acquisitionDate: string | null; currency: string;
  warrantyUntil: string | null; notes: string | null; customFields: Record<string, string | number | boolean>; version: number; archived: boolean; createdAt: string; updatedAt: string;
  /** Absent unless the signed-in person holds assets.view_cost. */
  acquisitionCost?: number;
  holderUserId?: string | null; holderName?: string | null; photoId?: string | null;
  vendorId?: string | null; vendorName?: string | null; modelId?: string | null; modelName?: string | null;
  parentAssetId?: string | null; parentTag?: string | null; parentName?: string | null; childCount?: number;
};
export type AssetEventItem = { id: number; ts: string; actor: string; type: string; fromStatus: string | null; toStatus: string | null; reason: string | null };
export type AssetCount = { label: string; count: number };
export type AssetSummary = {
  total: number; archived: number; byStatus: AssetCount[]; byCategory: AssetCount[]; byLocation: AssetCount[];
  warrantyExpiringSoon: number; warrantyExpired: number; withoutLocation: number;
  /** Absent unless the signed-in person holds assets.view_cost. */
  costByCurrency?: { currency: string; total: number }[];
};
export type AssetImportResult = { dryRun: boolean; total: number; created: number; failed: number; rows: { line: number; name: string; tag: string | null; status: "ok" | "error"; message: string | null }[] };
export type HolderOption = { id: string; name: string; email: string; department: string | null };
export type AssignmentItem = {
  id: string; holderUserId: string; holderName: string; assignedAt: string; assignedByName: string | null; conditionOut: string; noteOut: string | null; dueDate: string | null;
  returnedAt: string | null; returnedByName: string | null; conditionIn: string | null; noteIn: string | null;
  receiptNo?: string | null; acknowledgedAt?: string | null; transferredFromName?: string | null;
};
export type MyAssetItem = { id: string; tag: string; name: string; categoryName: string; locationName: string | null; assignedAt: string; dueDate: string | null; conditionOut: string; warrantyUntil: string | null; assignmentId: string; receiptNo: string | null; acknowledgedAt: string | null;
  meterUnit: MeterUnit; meterValue: number | null; nextRenewalKind: RenewalKind | null; nextRenewalTitle: string | null; nextRenewalOn: string | null };
export type HandoverReceipt = {
  id: string; receiptNo: string | null; kind: "Handover" | "Transfer"; assetTag: string; assetName: string; serialNo: string | null; categoryName: string; modelName: string | null; locationName: string | null;
  toName: string; toDepartment: string | null; fromName: string | null; givenByName: string | null; assignedAt: string; condition: string; note: string | null; dueDate: string | null;
  acknowledgedAt: string | null; returnedAt: string | null; canAcknowledge: boolean;
};
export type StatusOption = { status: string; needsReason: boolean };
export type AssetRequestItem = {
  id: string; requesterId: string; requesterName: string; requesterEmail: string; kind: "NewAsset" | "ReportDamaged" | "ReportLost"; categoryId: string | null; categoryName: string | null;
  assetId: string | null; assetTag: string | null; assetName: string | null; reason: string; neededBy: string | null; status: "Pending" | "Approved" | "Rejected" | "Cancelled" | "Fulfilled";
  createdAt: string; decidedByName: string | null; decidedAt: string | null; decisionNote: string | null; fulfilledAssetTag: string | null;
};
export type StocktakeSummary = {
  id: string; name: string; status: "Open" | "Closed"; scopeLocationName: string | null; scopeCategoryName: string | null; startedAt: string; startedByName: string | null; closedAt: string | null;
  expected: number; found: number; missing: number; foundElsewhere: number; damaged: number; pending: number; unexpected: number; unresolved: number; foundPercent: number;
  samplePercent?: number | null; scopeTotal?: number | null; scheduled?: boolean;
};
export type StocktakeScheduleRow = { id: string; name: string; locationId: string | null; locationName: string | null; categoryId: string | null; categoryName: string | null; samplePercent: number | null; everyMonths: number; nextDueDate: string; active: boolean; lastRunAt: string | null; lastStocktakeId: string | null; version: number };
export type StocktakeItemRow = {
  id: string; assetId: string; tag: string; name: string; categoryName: string; unexpected: boolean; expectedLocation: string | null; result: "Pending" | "Found" | "Missing" | "FoundElsewhere" | "Damaged";
  foundLocation: string | null; countedAt: string | null; countedByName: string | null; note: string | null; resolution: "None" | "Corrected" | "MarkedLost" | "Maintenance" | "Explained"; resolutionNote: string | null; needsResolution: boolean;
};
export type ChecklistStep = { text: string; done: boolean };
export type WorkOrderListItem = {
  id: string; number: string; assetId: string; assetTag: string; assetName: string; title: string; kind: "Corrective" | "Preventive"; priority: "Low" | "Medium" | "High" | "Urgent";
  status: "Open" | "Assigned" | "InProgress" | "Completed" | "Closed" | "Cancelled"; dueDate: string | null; assignedTo: string | null; assignedToName: string | null; overdue: boolean; createdAt: string;
};
export type WorkOrderCostItem = { id: string; kind: string; description: string; amount?: number; currency: string; hours: number | null; createdAt: string; byName: string | null };
export type WorkOrderDetail = {
  id: string; number: string; assetId: string; assetTag: string; assetName: string; assetStatus: string; title: string; description: string | null; kind: WorkOrderListItem["kind"]; priority: WorkOrderListItem["priority"];
  status: WorkOrderListItem["status"]; dueDate: string | null; assignedTo: string | null; assignedToName: string | null; requestedByName: string | null; overdue: boolean; checklist: ChecklistStep[]; resolution: string | null;
  createdAt: string; startedAt: string | null; completedAt: string | null; closedAt: string | null; scheduleId: string | null; version: number; costs: WorkOrderCostItem[]; totalHours: number | null;
  costTotals?: { currency: string; total: number }[];
};
export type MaintenanceSchedule = {
  id: string; assetId: string; assetTag: string; assetName: string; title: string; everyDays: number; leadDays: number; nextDueDate: string; active: boolean; priority: string;
  assignedTo: string | null; assignedToName: string | null; checklist: string[]; version: number;
  /** "Or every so many km/hours, whichever comes first". */
  everyMeter: number | null; leadMeter: number; nextDueMeter: number | null; meterUnit: MeterUnit; meterValue: number | null;
};
export type MaintenanceSummary = {
  open: number; inProgress: number; overdue: number; completedLast30Days: number; mttrHours: number | null; correctiveCompleted90: number; pmCompliancePercent: number | null; pmDue90: number;
  costLast90Days?: { currency: string; total: number }[];
};
export type FinanceSettings = { capitalizationThreshold: number; defaultMethod: "StraightLine" | "DecliningBalance" };
export type AssetFinance = {
  assetId: string; tag: string; name: string; status: string; cost: number | null; currency: string; method: "None" | "StraightLine" | "DecliningBalance"; usefulLifeMonths: number | null; residualValue: number; start: string | null;
  eligible: boolean; reason: string | null; accumulated: number; bookValue: number | null; entries: number; nextAmount: number | null; nextPeriod: string | null; policyLocked: boolean; adjustments?: number; fiscalGroup?: string; fiscalMethod?: string; fiscalAccumulated?: number | null;
};
export type FiscalRow = { assetId: string; tag: string; name: string; group: string; method: string; currency: string; cost: number; fiscalForYear: number; fiscalAccumulated: number; fiscalBookValue: number; commercialForYear: number; difference: number };
export type FiscalReport = { year: number; rows: FiscalRow[]; totals: { currency: string; cost: number; fiscalForYear: number; commercialForYear: number; difference: number; fiscalBookValue: number }[]; truncated: boolean };
export type DepreciationAdjustment = { id: string; assetId: string; tag: string; name: string; period: string; correctsPeriod: string; amount: number; currency: string; reason: string; createdByName: string | null; createdAt: string };
export type DepreciationRow = { id: string; assetId: string; tag: string; name: string; period: string; amount: number; accumulatedAfter: number; bookValueAfter: number; method: string; currency: string };
export type DepreciationPage = { data: DepreciationRow[]; page: number; pageSize: number; total: number; totalAmount: number | null; totals?: { currency: string; amount: number }[]; periodStatus: "Open" | "Closed"; period: string };
export type FinancePeriod = { period: string; status: "Open" | "Closed"; entries: number; amount: number | null; amounts?: { currency: string; amount: number }[] };
export type FinanceSummary = { depreciating: number; belowThreshold: number; noPolicy: number; totals: { currency: string; cost: number; accumulated: number; bookValue: number }[] };
export type DisposalRow = {
  id: string; assetId: string; tag: string; name: string; kind: string; date: string; proceeds: number; currency: string; note: string | null; status: "Requested" | "Approved" | "Rejected"; requestedByName: string | null;
  requestedAt: string; decidedByName: string | null; decidedAt: string | null; decisionNote: string | null; bookValue: number | null; gainLoss: number | null; requestedById?: string | null;
};
export type ReportInfo = { key: string; title: string; description: string; needsCost: boolean; filters: string[] };
export type ReportResult = { key: string; title: string; columns: string[]; rows: (string | null)[][]; truncated: boolean };
export type AssetFile = { id: string; kind: "Photo" | "Document"; fileName: string; contentType: string; size: number; description: string | null; isPrimary: boolean; uploadedAt: string; uploadedByName: string | null };
export type AssetVendor = { id: string; name: string; contactName: string | null; email: string | null; phone: string | null; taxId: string | null; notes: string | null; archived: boolean; version: number; assetCount: number };
export type AssetModelRow = { id: string; categoryId: string; categoryName: string; brand: string; name: string; notes: string | null; archived: boolean; version: number; assetCount: number };
// ── integrations ──
export type IntegrationCatalog = { scopes: string[]; events: string[] };
export type ApiKeyRow = { id: string; name: string; prefix: string; scopes: string[]; expiresAt: string | null; createdAt: string; createdByName: string | null; lastUsedAt: string | null; revokedAt: string | null; active: boolean };
export type WebhookRow = { id: string; name: string; url: string; events: string[]; active: boolean; consecutiveFailures: number; disabledReason: string | null; createdAt: string; version: number; pending: number; lastDeliveredAt: string | null };
export type DeliveryRow = { id: string; eventType: string; createdAt: string; attempts: number; status: "Waiting" | "Retrying" | "Delivered" | "Failed"; lastStatus: number | null; lastError: string | null; deliveredAt: string | null };
// ── analytics ──
export type AnCount = { label: string; value: number };
export type AnPoint = { label: string; value: number };
export type AnMoney = { currency: string; value: number };
export type AnTrend = { name: string; points: AnPoint[] };
export type RegisterAnalytics = {
  total: number; archived: number; utilizationPercent: number; byStatus: AnCount[]; byCategory: AnCount[]; byLocation: AnCount[]; byAge: AnCount[]; addedPerMonth: AnPoint[];
  warrantyExpired: number; warrantyWithin30: number; warrantyWithin90: number; withoutWarranty: number; topVendors: AnCount[]; topModels: AnCount[]; costByCurrency?: AnMoney[]; costByCategory?: AnCount[];
};
export type CustodyAnalytics = {
  heldNow: number; overdueNow: number; dueIn7Days: number; avgHoldingDays: number | null; handOversPerMonth: AnPoint[]; returnsPerMonth: AnPoint[]; transfersPerMonth: AnPoint[]; returnCondition: AnCount[];
  topHolders: AnCount[]; requestsPending: number; requestsByStatus: AnCount[]; avgDecisionHours: number | null; requestsPerMonth: AnPoint[]; receiptsUnconfirmed: number;
};
export type StocktakeAnalytics = { counts: number; open: number; latestAccuracy: number | null; avgAccuracy: number | null; avgDaysToClose: number | null; accuracyPerCount: AnPoint[]; differences: AnCount[]; resolutions: AnCount[]; openProgressPercent: number | null };
export type MaintenanceAnalytics = {
  open: number; overdue: number; avgDaysToComplete: number | null; preventiveSharePercent: number; byStatus: AnCount[]; byPriority: AnCount[]; createdPerMonth: AnPoint[]; completedPerMonth: AnPoint[];
  topAssets: AnCount[]; activeSchedules: number; schedulesDueIn30Days: number; costPerMonth?: AnTrend[]; costByKind?: AnCount[];
};
export type FinanceAnalytics = {
  depreciating: number; noPolicy: number; belowThreshold: number; currencies: { currency: string; cost: number; accumulated: number; bookValue: number; depreciationPerMonth: AnPoint[]; bookValueTrend: AnPoint[] }[];
  bookValueByCategory: AnCount[]; disposals: AnCount[]; gainLossPerMonth: AnTrend[]; openMonths: number; closedMonths: number; corrections: number; correctionTotals: AnMoney[];
};
export type AnalyticsOverview = { register: RegisterAnalytics | null; custody: CustodyAnalytics | null; stocktake: StocktakeAnalytics | null; maintenance: MaintenanceAnalytics | null; finance: FinanceAnalytics | null; mine: { holding: number; dueSoon: number; overdue: number; unconfirmed: number; requestsPending: number; renewalsDue: number };
  renewals?: RenewalSummary; stock?: { items: number; low: number } };
export type BulkCreated = { id: string; tag: string; name: string; serialNo: string | null };

export type IdentifierItem = { id: string; kind: string; value: string; status: "Active" | "Retired"; createdAt: string; createdByName: string | null; retiredAt: string | null };
export type PairImportRow = { line: number; tag: string; epc: string; result: "ok" | "error"; reason: string | null };
export type PairImportResult = { rows: PairImportRow[]; ok: number; errors: number; saved: boolean };
export type CountBatchResult = { received: number; counted: number; recounted: number; unexpected: number; unknown: string[]; refused: { epc: string; reason: string }[] };

// ── vehicles and other metered assets ──
export type MeterUnit = "None" | "Km" | "Hours";
export type MeterReadingItem = { id: string; value: number; unit: MeterUnit; readAt: string; meterReplaced: boolean; note: string | null; byName: string | null };
export type MeterView = { unit: MeterUnit; value: number | null; readAt: string | null; canRecord: boolean; readings: MeterReadingItem[] };
export type ReadingRecorded = { meter: MeterView; workOrdersCreated: number };
export type RenewalKind = "Registration" | "RoadTax" | "Inspection" | "Insurance" | "Permit" | "Other";
export type RenewalItem = {
  id: string; assetId: string; assetTag: string; assetName: string; kind: RenewalKind; title: string | null; number: string | null; expiresOn: string; remindDaysBefore: number; notes: string | null;
  state: "Expired" | "DueSoon" | "Ok"; daysLeft: number; holderName: string | null; locationName: string | null; version: number; updatedAt: string;
};
export type RenewalSummary = { expired: number; dueSoon: number; total: number };
// ── consumables (ATK, APD, mess supplies) ──
export type StockItemRow = {
  id: string; code: string; name: string; group: string; unit: string; minQty: number; onHand: number; low: boolean; locations: number; archived: boolean; version: number; currency: string;
  avgCost?: number; value?: number;
};
export type StockMovementKind = "Receipt" | "Issue" | "TransferOut" | "TransferIn" | "Adjustment";
export type StockMovementRow = {
  id: string; ts: string; kind: StockMovementKind; qty: number; balanceAfter: number; locationId: string; locationName: string; reference: string | null; issuedToUserId: string | null; issuedToName: string | null;
  costCenterName: string | null; note: string | null; actorLabel: string; cost?: number;
};
export type StockItemDetail = { item: StockItemRow; notes: string | null; balances: { locationId: string; locationName: string; qty: number }[]; movements: StockMovementRow[] };
export type StockSummary = { items: number; low: number; groups: string[]; value?: { currency: string; total: number }[] };
export type MyStockIssue = { id: string; ts: string; code: string; name: string; group: string; unit: string; qty: number; locationName: string; note: string | null };

// ── fuel (BBM) ──
/** amount is absent without assets.view_cost. */
export type FuelItem = {
  id: string; assetId: string; assetTag: string; assetName: string; filledOn: string; litres: number; amount?: number; currency: string; odometerKm: number; station: string | null; note: string | null;
  hasReceipt: boolean; kmSinceLast: number | null; kmPerLitre: number | null; byName: string | null; createdAt: string; voided: boolean; voidReason: string | null;
};
export type FuelLog = { assetId: string; entries: FuelItem[]; totalLitres: number; kmDriven: number | null; kmPerLitre: number | null; totals?: { currency: string; total: number }[]; canAdd: boolean; canVoid: boolean; canSeeCost: boolean };
