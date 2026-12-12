const dhakaDateTimeFormatter = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'Asia/Dhaka',
  dateStyle: 'medium',
  timeStyle: 'medium',
  hour12: true,
});

const dhakaDateFormatter = new Intl.DateTimeFormat('en-CA', {
  timeZone: 'Asia/Dhaka',
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
});

/**
 * Formats any ISO timestamp from the API strictly in Asia/Dhaka (UTC+6),
 * regardless of the cashier's browser/OS timezone setting.
 */
export function formatDhakaDateTime(isoString: string, includeTzLabel = false): string {
  if (!isoString) return '—';
  const date = new Date(isoString);
  if (Number.isNaN(date.getTime())) return isoString;
  const formatted = dhakaDateTimeFormatter.format(date);
  return includeTzLabel ? `${formatted} (BDT / UTC+6)` : formatted;
}

/**
 * Returns today's date in Asia/Dhaka (UTC+6) as YYYY-MM-DD.
 */
export function getTodayDhakaDateString(): string {
  return dhakaDateFormatter.format(new Date());
}

/**
 * Converts an HTML <input type="datetime-local" /> value entered by the cashier
 * explicitly into an Asia/Dhaka (+06:00) ISO-8601 string (e.g. 2026-12-12T14:30:00+06:00),
 * ignoring whatever local timezone the browser is running in.
 */
export function dhakaDateTimeLocalToIso(localValue: string): string | undefined {
  const trimmed = localValue.trim();
  if (!trimmed) return undefined;

  // datetime-local gives "YYYY-MM-DDTHH:mm" or "YYYY-MM-DDTHH:mm:ss"
  const [, timePart = ''] = trimmed.split('T');
  const colonCount = (timePart.match(/:/g) || []).length;
  if (colonCount === 1) {
    return `${trimmed}:00+06:00`;
  }
  return `${trimmed}+06:00`;
}

/**
 * Formats whole BDT Taka amounts cleanly (handles negative net collections too).
 */
export function formatTaka(amount: number): string {
  const abs = Math.abs(Math.trunc(amount)).toLocaleString('en-IN');
  return amount < 0 ? `-৳ ${abs}` : `৳ ${abs}`;
}

/**
 * Exact half-up rounding (0.5 -> 1, matching .NET MidpointRounding.AwayFromZero)
 * for non-negative fee * discountPercent / 100 previews.
 */
export function roundHalfUp(value: number): number {
  return Math.floor(value + 0.5 + 1e-9);
}

export interface CoursePreview {
  courseId: string;
  courseName: string;
  fee: number;
  discount: number;
  payable: number;
}

export interface EnrollmentFeePreview {
  totalFee: number;
  totalDiscount: number;
  totalPayable: number;
  courses: CoursePreview[];
}

/**
 * Client-side preview mirroring Ledger.Domain.Services.FeeCalculator (half-up + penny allocation).
 * Note: Backend POST /students remains the authoritative source of truth.
 */
export function previewEnrollmentFees(
  selectedCourses: { id: string; name: string; currentFee: number }[],
  discountPercent: number
): EnrollmentFeePreview {
  if (selectedCourses.length === 0) {
    return { totalFee: 0, totalDiscount: 0, totalPayable: 0, courses: [] };
  }
  const safePct = Number.isFinite(discountPercent)
    ? Math.min(100, Math.max(0, discountPercent))
    : 0;

  const totalFee = selectedCourses.reduce((sum, c) => sum + c.currentFee, 0);
  const totalDiscount = roundHalfUp((totalFee * safePct) / 100);
  const totalPayable = totalFee - totalDiscount;

  const discounts = selectedCourses.map((c) => roundHalfUp((c.currentFee * safePct) / 100));
  let delta = totalDiscount - discounts.reduce((s, d) => s + d, 0);

  for (let i = discounts.length - 1; i >= 0 && delta !== 0; i--) {
    const fee = selectedCourses[i].currentFee;
    const adjusted = Math.min(fee, Math.max(0, discounts[i] + delta));
    delta -= adjusted - discounts[i];
    discounts[i] = adjusted;
  }

  return {
    totalFee,
    totalDiscount,
    totalPayable,
    courses: selectedCourses.map((c, idx) => ({
      courseId: c.id,
      courseName: c.name,
      fee: c.currentFee,
      discount: discounts[idx],
      payable: c.currentFee - discounts[idx],
    })),
  };
}
