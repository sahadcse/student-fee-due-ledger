import type {
  BranchDto,
  BranchDueReportDto,
  CourseDto,
  CreateBranchRequest,
  CreatePaymentRequest,
  CreateProgramRequest,
  DailyCollectionReportDto,
  EnrolledStudentDto,
  EnrollStudentRequest,
  PaymentCreatedDto,
  PaymentReversedDto,
  ProgramDto,
  ReversePaymentRequest,
  StudentLedgerDto,
  StudentListItemDto,
} from './types';

const runtimeApiUrl =
  typeof window !== 'undefined'
    ? window.__LEDGER_CONFIG__?.VITE_API_BASE_URL?.trim()
    : undefined;

export const API_BASE_URL = (
  runtimeApiUrl ||
  import.meta.env.VITE_API_BASE_URL?.trim() ||
  'http://localhost:8080'
).replace(/\/+$/, '');

export class ApiError extends Error {
  readonly status: number;
  readonly code: string;

  constructor(message: string, status: number, code: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
  }
}

export function extractErrorMessage(err: unknown): string {
  if (err instanceof ApiError) return err.message;
  if (err instanceof Error) return err.message;
  return 'একটি অপ্রত্যাশিত ত্রুটি ঘটেছে (An unexpected error occurred).';
}

interface RequestOptions {
  method?: 'GET' | 'POST' | 'PATCH';
  body?: unknown;
  idempotencyKey?: string;
}

async function request<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const headers: Record<string, string> = {
    Accept: 'application/json',
  };

  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json';
  }
  if (options.idempotencyKey) {
    headers['Idempotency-Key'] = options.idempotencyKey;
  }

  let response: Response;
  try {
    response = await fetch(`${API_BASE_URL}${path}`, {
      method: options.method ?? 'GET',
      headers,
      body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
    });
  } catch {
    throw new ApiError(
      `সার্ভারের সাথে যোগাযোগ করা যাচ্ছে না (Backend server unreachable at ${API_BASE_URL}). দয়া করে সার্ভার চালু আছে কি না দেখুন।`,
      0,
      'NETWORK_ERROR'
    );
  }

  const rawText = await response.text();
  let parsed: unknown = null;
  if (rawText) {
    try {
      parsed = JSON.parse(rawText);
    } catch {
      parsed = null;
    }
  }

  if (!response.ok) {
    const obj = parsed as { error?: string; code?: string } | null;
    const serverMessage =
      obj && typeof obj.error === 'string' && obj.error.trim().length > 0
        ? obj.error
        : `সার্ভার ত্রুটি (HTTP ${response.status}). অনুগ্রহ করে আবার চেষ্টা করুন।`;
    const code = obj && typeof obj.code === 'string' ? obj.code : `HTTP_${response.status}`;
    throw new ApiError(serverMessage, response.status, code);
  }

  return parsed as T;
}

export const api = {
  // Branches
  getBranches: () => request<BranchDto[]>('/branches'),
  createBranch: (body: CreateBranchRequest) =>
    request<BranchDto>('/branches', { method: 'POST', body }),

  // Programs & Courses
  getPrograms: () => request<ProgramDto[]>('/programs'),
  createProgram: (body: CreateProgramRequest) =>
    request<ProgramDto>('/programs', { method: 'POST', body }),
  updateCourseFee: (courseId: string, fee: number) =>
    request<CourseDto>(`/courses/${courseId}`, { method: 'PATCH', body: { fee } }),

  // Students
  enrollStudent: (body: EnrollStudentRequest, idempotencyKey: string) =>
    request<EnrolledStudentDto>('/students', {
      method: 'POST',
      body,
      idempotencyKey,
    }),
  getStudents: (search?: string) => {
    const q = search?.trim();
    const qs = q ? `?search=${encodeURIComponent(q)}` : '';
    return request<StudentListItemDto[]>(`/students${qs}`);
  },
  getStudentLedger: (studentId: string) =>
    request<StudentLedgerDto>(`/students/${studentId}`),

  // Payments & Reversals
  createPayment: (studentId: string, body: CreatePaymentRequest, idempotencyKey: string) =>
    request<PaymentCreatedDto>(`/students/${studentId}/payments`, {
      method: 'POST',
      body,
      idempotencyKey,
    }),
  reversePayment: (paymentId: string, body: ReversePaymentRequest, idempotencyKey: string) =>
    request<PaymentReversedDto>(`/payments/${paymentId}/reversal`, {
      method: 'POST',
      body,
      idempotencyKey,
    }),

  // Reports
  getDailyCollections: (branchId: string, date: string) =>
    request<DailyCollectionReportDto>(
      `/branches/${branchId}/collections?date=${encodeURIComponent(date)}`
    ),
  getBranchDueReport: (branchId: string) =>
    request<BranchDueReportDto>(`/branches/${branchId}/due-report`),
};
