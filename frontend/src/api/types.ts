export interface ApiErrorPayload {
  error: string;
  code: string;
}

export interface BranchDto {
  id: string;
  name: string;
  branchCode: string;
  createdAt: string;
}

export interface CreateBranchRequest {
  name: string;
  branchCode?: string;
}

export interface CourseDto {
  id: string;
  programId: string;
  name: string;
  currentFee: number;
  updatedAt: string;
}

export interface ProgramDto {
  id: string;
  name: string;
  createdAt: string;
  courses: CourseDto[];
}

export interface CreateProgramRequest {
  name: string;
  courses: { name: string; fee: number }[];
}

export interface EnrollStudentRequest {
  branchId: string;
  programId: string;
  courseIds: string[];
  name: string;
  mobile: string;
  discountPercent: number;
}

export interface StudentCourseDto {
  courseId: string;
  courseName: string;
  fee: number;
  discount: number;
  payable: number;
}

export interface EnrolledStudentDto {
  id: string;
  name: string;
  mobile: string;
  enrolledBranchId: string;
  enrolledBranchName: string;
  programId: string;
  programName: string;
  discountPercent: number;
  totalFee: number;
  totalDiscount: number;
  totalPayable: number;
  totalPaid: number;
  due: number;
  enrolledAt: string;
  courses: StudentCourseDto[];
}

export interface StudentListItemDto {
  id: string;
  name: string;
  mobile: string;
  enrolledBranchId: string;
  enrolledBranchName: string;
  programId: string;
  programName: string;
  discountPercent: number;
  totalFee: number;
  totalDiscount: number;
  totalPayable: number;
  totalPaid: number;
  due: number;
  enrolledAt: string;
}

export interface ReversalDto {
  id: string;
  reason: string;
  reversedAt: string;
  reversedByBranchId: string;
  reversedByBranchName: string;
}

export interface PaymentDto {
  id: string;
  receiptNumber: string;
  amount: number;
  branchId: string;
  branchName: string;
  receivedAt: string;
  createdAt: string;
  isReversed: boolean;
  reversal: ReversalDto | null;
}

export interface StudentLedgerDto {
  id: string;
  name: string;
  mobile: string;
  enrolledBranchId: string;
  enrolledBranchName: string;
  programId: string;
  programName: string;
  discountPercent: number;
  totalFee: number;
  totalDiscount: number;
  totalPayable: number;
  totalPaid: number;
  due: number;
  enrolledAt: string;
  courses: StudentCourseDto[];
  payments: PaymentDto[];
}

export interface CreatePaymentRequest {
  branchId: string;
  amount: number;
  receivedAt?: string;
}

export interface PaymentCreatedDto {
  id: string;
  studentId: string;
  branchId: string;
  branchName: string;
  receiptNumber: string;
  amount: number;
  receivedAt: string;
  createdAt: string;
  remainingDue: number;
}

export interface ReversePaymentRequest {
  reversedByBranchId: string;
  reason: string;
}

export interface PaymentReversedDto {
  id: string;
  paymentId: string;
  receiptNumber: string;
  amount: number;
  originalBranchId: string;
  reversedByBranchId: string;
  reason: string;
  reversedAt: string;
  updatedStudentDue: number;
}

export interface CollectionPaymentItemDto {
  paymentId: string;
  receiptNumber: string;
  studentId: string;
  studentName: string;
  studentMobile: string;
  amount: number;
  receivedAt: string;
  isReversed: boolean;
}

export interface CollectionReversalItemDto {
  reversalId: string;
  paymentId: string;
  receiptNumber: string;
  studentId: string;
  studentName: string;
  amount: number;
  originalReceivedAt: string;
  reversedAt: string;
  reversedByBranchId: string;
  reversedByBranchName: string;
  reason: string;
}

export interface DailyCollectionReportDto {
  branchId: string;
  branchName: string;
  branchCode: string;
  date: string;
  timezone: string;
  paymentCount: number;
  grossCollection: number;
  reversalCount: number;
  totalReversals: number;
  netCollection: number;
  payments: CollectionPaymentItemDto[];
  reversals: CollectionReversalItemDto[];
}

export interface ProgramDueItemDto {
  programId: string;
  programName: string;
  studentCount: number;
  totalFee: number;
  totalDiscount: number;
  totalPayable: number;
  totalPaid: number;
  totalDue: number;
}

export interface BranchDueReportDto {
  branchId: string;
  branchName: string;
  branchCode: string;
  totalStudents: number;
  totalPayable: number;
  totalPaid: number;
  totalDue: number;
  programs: ProgramDueItemDto[];
}
