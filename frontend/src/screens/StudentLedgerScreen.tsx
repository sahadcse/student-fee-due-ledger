import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { api, extractErrorMessage } from '../api/client';
import type {
  BranchDto,
  PaymentCreatedDto,
  PaymentDto,
  StudentLedgerDto,
} from '../api/types';
import { AlertBanner } from '../components/AlertBanner';
import {
  dhakaDateTimeLocalToIso,
  formatDhakaDateTime,
  formatTaka,
} from '../utils/dhakaTime';
import { generateIdempotencyKey } from '../utils/idempotency';

interface StudentLedgerScreenProps {
  studentId: string;
  activeBranch: BranchDto | null;
  onBackToList: () => void;
}

export function StudentLedgerScreen({
  studentId,
  activeBranch,
  onBackToList,
}: StudentLedgerScreenProps) {
  const [ledger, setLedger] = useState<StudentLedgerDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);

  // Payment form state
  const [amountInput, setAmountInput] = useState('');
  const [receivedAtLocal, setReceivedAtLocal] = useState('');
  const [paymentSubmitting, setPaymentSubmitting] = useState(false);
  const paymentLockRef = useRef(false);
  const paymentIdemKeyRef = useRef<string>(generateIdempotencyKey());
  const [paymentError, setPaymentError] = useState<string | null>(null);
  const [lastReceipt, setLastReceipt] = useState<PaymentCreatedDto | null>(null);

  // Reversal modal/inline state
  const [reversingPayment, setReversingPayment] = useState<PaymentDto | null>(null);
  const [reversalReason, setReversalReason] = useState('');
  const [reversalSubmitting, setReversalSubmitting] = useState(false);
  const reversalLockRef = useRef(false);
  const reversalIdemKeyRef = useRef<string>(generateIdempotencyKey());
  const [reversalError, setReversalError] = useState<string | null>(null);
  const [reversalSuccess, setReversalSuccess] = useState<string | null>(null);

  const rotatePaymentKey = () => {
    paymentIdemKeyRef.current = generateIdempotencyKey();
  };

  const rotateReversalKey = () => {
    reversalIdemKeyRef.current = generateIdempotencyKey();
  };

  const loadLedger = useCallback(async () => {
    setLoading(true);
    setLoadError(null);
    try {
      const data = await api.getStudentLedger(studentId);
      setLedger(data);
    } catch (err) {
      setLoadError(extractErrorMessage(err));
    } finally {
      setLoading(false);
    }
  }, [studentId]);

  useEffect(() => {
    setLastReceipt(null);
    setPaymentError(null);
    setReversalError(null);
    setReversalSuccess(null);
    setReversingPayment(null);
    setAmountInput('');
    setReceivedAtLocal('');
    rotatePaymentKey();
    rotateReversalKey();
    void loadLedger();
  }, [studentId, loadLedger]);

  // Rotate pending keys if cashier switches active branch
  useEffect(() => {
    rotatePaymentKey();
    rotateReversalKey();
  }, [activeBranch?.id]);

  const handleTakePayment = async (e: FormEvent) => {
    e.preventDefault();
    // Synchronous ref lock prevents double-click within the same render frame (< 5ms)
    if (paymentLockRef.current) return;

    if (!activeBranch) {
      setPaymentError('টাকা জমা নেওয়ার আগে উপরে একটি Active Branch নির্বাচন করুন।');
      return;
    }

    const rawAmount = amountInput.trim();
    const parsedAmount = Number(rawAmount);
    if (!rawAmount || !Number.isInteger(parsedAmount) || parsedAmount <= 0) {
      setPaymentError('টাকার পরিমাণ অবশ্যই ধনাত্মক পূর্ণসংখ্যা (কমপক্ষে ১ টাকা) হতে হবে।');
      return;
    }

    const receivedAtIso = dhakaDateTimeLocalToIso(receivedAtLocal);

    paymentLockRef.current = true;
    setPaymentSubmitting(true);
    setPaymentError(null);

    try {
      const created = await api.createPayment(
        studentId,
        {
          branchId: activeBranch.id,
          amount: parsedAmount,
          receivedAt: receivedAtIso,
        },
        paymentIdemKeyRef.current
      );

      // Rotate Idempotency-Key ONLY after 201 Created succeeds
      rotatePaymentKey();
      setLastReceipt(created);
      setAmountInput('');
      setReceivedAtLocal('');
      await loadLedger();
    } catch (err) {
      setPaymentError(extractErrorMessage(err));
    } finally {
      paymentLockRef.current = false;
      setPaymentSubmitting(false);
    }
  };

  const openReversalDialog = (payment: PaymentDto) => {
    setReversingPayment(payment);
    setReversalReason('');
    setReversalError(null);
    rotateReversalKey();
  };

  const handleConfirmReversal = async (e: FormEvent) => {
    e.preventDefault();
    if (reversalLockRef.current || !reversingPayment) return;

    if (!activeBranch) {
      setReversalError('Reverse করার আগে উপরে একটি Active Branch নির্বাচন করুন।');
      return;
    }

    const trimmedReason = reversalReason.trim();
    if (!trimmedReason) {
      setReversalError('রিভার্স করার কারণ লিখুন (Reversal reason is mandatory).');
      return;
    }

    reversalLockRef.current = true;
    setReversalSubmitting(true);
    setReversalError(null);
    setReversalSuccess(null);

    try {
      const reversed = await api.reversePayment(
        reversingPayment.id,
        {
          reversedByBranchId: activeBranch.id,
          reason: trimmedReason,
        },
        reversalIdemKeyRef.current
      );

      rotateReversalKey();
      setReversingPayment(null);
      setReversalReason('');
      setReversalSuccess(
        `রসিদ #${reversed.receiptNumber} (${formatTaka(reversed.amount)}) সফলভাবে রিভার্স হয়েছে। শিক্ষার্থীর বর্তমান বাকি: ${formatTaka(reversed.updatedStudentDue)}।`
      );
      await loadLedger();
    } catch (err) {
      setReversalError(extractErrorMessage(err));
    } finally {
      reversalLockRef.current = false;
      setReversalSubmitting(false);
    }
  };

  if (loading && !ledger) {
    return (
      <div className="bg-white border border-slate-200 rounded-lg p-8 text-center text-sm text-slate-600">
        শিক্ষার্থীর লেজার লোড হচ্ছে...
      </div>
    );
  }

  if (loadError && !ledger) {
    return (
      <div className="space-y-4">
        <button
          type="button"
          onClick={onBackToList}
          className="px-3 py-1.5 text-xs font-semibold bg-white border border-slate-300 rounded hover:bg-slate-50"
        >
          ← শিক্ষার্থী তালিকায় ফিরুন
        </button>
        <AlertBanner type="error" message={loadError} />
      </div>
    );
  }

  if (!ledger) return null;

  return (
    <div className="space-y-6">
      {/* Top navigation & student metadata header */}
      <div className="flex items-center justify-between gap-3">
        <button
          type="button"
          onClick={onBackToList}
          className="px-3 py-1.5 text-xs font-semibold bg-white border border-slate-300 rounded hover:bg-slate-100"
        >
          ← Student তালিকায় ফিরুন
        </button>
        <button
          type="button"
          onClick={() => void loadLedger()}
          className="px-3 py-1.5 text-xs font-semibold bg-white border border-slate-300 rounded hover:bg-slate-100"
        >
          ↻ Refresh Ledger
        </button>
      </div>

      {loadError && (
        <AlertBanner
          type="error"
          message={loadError}
          onDismiss={() => setLoadError(null)}
        />
      )}

      {/* Student Metadata Header */}
      <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-5 space-y-4">
        <div className="flex flex-col md:flex-row md:items-center md:justify-between gap-2">
          <div>
            <h2 className="text-xl font-bold text-slate-900">{ledger.name}</h2>
            <p className="text-sm text-slate-700 mt-0.5">
              মোবাইল: <span className="font-mono font-semibold">{ledger.mobile}</span> •
              প্রোগ্রাম: <strong>{ledger.programName}</strong> • ভর্তির শাখা:{' '}
              <strong>{ledger.enrolledBranchName}</strong>
            </p>
          </div>
          <div className="text-xs text-slate-600 md:text-right">
            <p>
              ডিসকাউন্ট হার: <strong>{ledger.discountPercent}%</strong>
            </p>
            <p>ভর্তির সময়: {formatDhakaDateTime(ledger.enrolledAt, true)}</p>
          </div>
        </div>

        {/* 5 Financial Summary Stat Cards */}
        <div className="grid grid-cols-2 sm:grid-cols-3 lg:grid-cols-5 gap-3 pt-2">
          <div className="bg-slate-50 border border-slate-200 rounded p-3">
            <p className="text-xs text-slate-600 font-medium">মোট ফি (Total Fee)</p>
            <p className="text-lg font-bold font-mono text-slate-900 mt-1">
              {formatTaka(ledger.totalFee)}
            </p>
          </div>
          <div className="bg-amber-50 border border-amber-200 rounded p-3">
            <p className="text-xs text-amber-800 font-medium">
              ডিসকাউন্ট ({ledger.discountPercent}%)
            </p>
            <p className="text-lg font-bold font-mono text-amber-800 mt-1">
              -{formatTaka(ledger.totalDiscount)}
            </p>
          </div>
          <div className="bg-slate-100 border border-slate-300 rounded p-3">
            <p className="text-xs text-slate-700 font-medium">প্রদেয় (Total Payable)</p>
            <p className="text-lg font-bold font-mono text-slate-900 mt-1">
              {formatTaka(ledger.totalPayable)}
            </p>
          </div>
          <div className="bg-emerald-50 border border-emerald-200 rounded p-3">
            <p className="text-xs text-emerald-800 font-medium">মোট জমা (Total Paid)</p>
            <p className="text-lg font-bold font-mono text-emerald-800 mt-1">
              {formatTaka(ledger.totalPaid)}
            </p>
          </div>
          <div
            className={`col-span-2 sm:col-span-1 border rounded p-3 ${
              ledger.due > 0
                ? 'bg-red-50 border-red-300'
                : 'bg-emerald-50 border-emerald-300'
            }`}
          >
            <p
              className={`text-xs font-semibold ${
                ledger.due > 0 ? 'text-red-800' : 'text-emerald-800'
              }`}
            >
              বর্তমান বাকি (Current Due)
            </p>
            <p
              className={`text-lg font-bold font-mono mt-1 ${
                ledger.due > 0 ? 'text-red-700' : 'text-emerald-800'
              }`}
            >
              {formatTaka(ledger.due)}
            </p>
          </div>
        </div>
      </section>

      {/* Course Breakdown + Take Payment Form */}
      <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
        {/* Course-wise Immutable Snapshot Breakdown */}
        <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-5 space-y-3 h-fit">
          <div>
            <h3 className="text-base font-bold text-slate-900">
              ভর্তিকৃত কোর্স ও ফি স্ন্যাপশট (Course-wise Breakdown)
            </h3>
            <p className="text-xs text-slate-500">
              ভর্তির সময় সংরক্ষিত অপরিবর্তনীয় ফি ও ডিসকাউন্ট বিভাজন।
            </p>
          </div>

          <div className="overflow-x-auto border border-slate-200 rounded">
            <table className="min-w-full text-sm divide-y divide-slate-200">
              <thead className="bg-slate-100 text-xs font-semibold text-slate-700">
                <tr>
                  <th className="px-3 py-2 text-left">Course Name</th>
                  <th className="px-3 py-2 text-right">Fee</th>
                  <th className="px-3 py-2 text-right">Discount</th>
                  <th className="px-3 py-2 text-right">Payable</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100 bg-white">
                {ledger.courses.map((c) => (
                  <tr key={c.courseId}>
                    <td className="px-3 py-2 font-medium text-slate-900">{c.courseName}</td>
                    <td className="px-3 py-2 text-right font-mono">{formatTaka(c.fee)}</td>
                    <td className="px-3 py-2 text-right font-mono text-amber-700">
                      -{formatTaka(c.discount)}
                    </td>
                    <td className="px-3 py-2 text-right font-mono font-semibold">
                      {formatTaka(c.payable)}
                    </td>
                  </tr>
                ))}
              </tbody>
              <tfoot className="bg-slate-50 font-bold text-slate-900 text-xs">
                <tr>
                  <td className="px-3 py-2">মোট (Total)</td>
                  <td className="px-3 py-2 text-right font-mono">
                    {formatTaka(ledger.totalFee)}
                  </td>
                  <td className="px-3 py-2 text-right font-mono text-amber-700">
                    -{formatTaka(ledger.totalDiscount)}
                  </td>
                  <td className="px-3 py-2 text-right font-mono">
                    {formatTaka(ledger.totalPayable)}
                  </td>
                </tr>
              </tfoot>
            </table>
          </div>
        </section>

        {/* টাকা নাও (Take Payment) Form */}
        <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-5 space-y-4">
          <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 pb-3 border-b border-slate-200">
            <div>
              <h3 className="text-base font-bold text-slate-900">
                টাকা নাও (Take Payment)
              </h3>
              <p className="text-xs text-slate-600">
                যেকোনো শাখায় টাকা জমা নেওয়া যাবে; রসিদ নম্বর হবে গ্রহণকারী শাখার ১০ সংখ্যার ক্রমিক।
              </p>
            </div>
            {activeBranch && (
              <span className="px-2.5 py-1 bg-slate-900 text-white text-xs font-semibold rounded shrink-0">
                রসিদ শাখা: {activeBranch.branchCode} - {activeBranch.name}
              </span>
            )}
          </div>

          {/* Prominent Green 10-Digit Receipt Banner */}
          {lastReceipt && (
            <div className="bg-emerald-50 border-2 border-emerald-500 rounded-md p-4 space-y-1">
              <div className="flex items-center justify-between">
                <span className="text-xs font-bold uppercase text-emerald-800">
                  পেমেন্ট সফল হয়েছে (Official Receipt Issued)
                </span>
                <button
                  type="button"
                  onClick={() => setLastReceipt(null)}
                  className="text-xs font-semibold text-emerald-900 hover:underline"
                >
                  ✕
                </button>
              </div>
              <p className="text-xl font-extrabold font-mono text-emerald-950 tracking-wider">
                Receipt #{lastReceipt.receiptNumber}
              </p>
              <p className="text-xs text-emerald-900">
                জমা: <strong>{formatTaka(lastReceipt.amount)}</strong> • শাখা:{' '}
                <strong>{lastReceipt.branchName}</strong> • অবশিষ্ট বাকি:{' '}
                <strong>{formatTaka(lastReceipt.remainingDue)}</strong>
              </p>
              <p className="text-xs text-emerald-800">
                সময়: {formatDhakaDateTime(lastReceipt.receivedAt, true)}
              </p>
            </div>
          )}

          {paymentError && (
            <AlertBanner
              type="error"
              message={paymentError}
              onDismiss={() => setPaymentError(null)}
            />
          )}

          {ledger.due === 0 ? (
            <div className="bg-emerald-50 border border-emerald-200 rounded p-4 text-sm text-emerald-900 font-medium">
              এই শিক্ষার্থীর সম্পূর্ণ ফি পরিশোধিত হয়েছে (Current Due = ৳ 0)। নতুন পেমেন্ট নেওয়ার প্রয়োজন নেই।
            </div>
          ) : (
            <form onSubmit={handleTakePayment} className="space-y-4">
              <div>
                <div className="flex items-center justify-between mb-1">
                  <label className="text-xs font-semibold text-slate-700">
                    জমার পরিমাণ (Amount in Whole Taka) *
                  </label>
                  <button
                    type="button"
                    onClick={() => {
                      rotatePaymentKey();
                      setAmountInput(String(ledger.due));
                    }}
                    className="text-xs font-semibold text-emerald-700 hover:text-emerald-900 underline"
                  >
                    Pay Full Due ({formatTaka(ledger.due)})
                  </button>
                </div>
                <input
                  type="number"
                  min={1}
                  step={1}
                  value={amountInput}
                  onChange={(e) => {
                    rotatePaymentKey();
                    setAmountInput(e.target.value);
                  }}
                  placeholder={`সর্বোচ্চ ${ledger.due} টাকা`}
                  className="w-full border border-slate-300 rounded px-3 py-2 text-sm font-mono focus:outline-none focus:ring-2 focus:ring-slate-900"
                />
              </div>

              <div>
                <label className="block text-xs font-semibold text-slate-700 mb-1">
                  টাকা নেওয়ার সময় (Received At — ঐচ্ছিক, Asia/Dhaka UTC+6)
                </label>
                <input
                  type="datetime-local"
                  value={receivedAtLocal}
                  onChange={(e) => {
                    rotatePaymentKey();
                    setReceivedAtLocal(e.target.value);
                  }}
                  className="w-full border border-slate-300 rounded px-3 py-2 text-sm font-mono focus:outline-none focus:ring-2 focus:ring-slate-900"
                />
                <p className="text-[11px] text-slate-500 mt-1">
                  ফাঁকা রাখলে বর্তমান সময় ব্যবহৃত হবে। প্রদত্ত সময় সর্বদা বাংলাদেশ সময় (+06:00) হিসেবে গণ্য হবে; ভবিষ্যতের সময় গ্রহণযোগ্য নয়।
                </p>
              </div>

              <button
                type="submit"
                disabled={paymentSubmitting || !activeBranch}
                className="w-full px-5 py-2.5 bg-emerald-700 text-white text-sm font-bold rounded hover:bg-emerald-800 disabled:opacity-50"
              >
                {paymentSubmitting
                  ? 'পেমেন্ট প্রসেস হচ্ছে...'
                  : 'টাকা নাও ও রসিদ তৈরি করুন (Take Payment)'}
              </button>
            </form>
          )}
        </section>
      </div>

      {/* Payments & Reversals History Table */}
      <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-5 space-y-4">
        <div>
          <h3 className="text-base font-bold text-slate-900">
            পেমেন্ট ও রিভার্সাল ইতিহাস (Payments &amp; Reversals Audit Trail)
          </h3>
          <p className="text-xs text-slate-600">
            কোনো পেমেন্ট মুছে ফেলা বা সম্পাদনা করা যায় না; ভুল হলে শুধুমাত্র একবার কারণ উল্লেখ করে Reverse করা যাবে।
          </p>
        </div>

        {reversalSuccess && (
          <AlertBanner
            type="success"
            message={reversalSuccess}
            onDismiss={() => setReversalSuccess(null)}
          />
        )}
        {reversalError && !reversingPayment && (
          <AlertBanner
            type="error"
            message={reversalError}
            onDismiss={() => setReversalError(null)}
          />
        )}

        {/* Inline Reversal Confirmation Box */}
        {reversingPayment && (
          <form
            onSubmit={handleConfirmReversal}
            className="bg-red-50 border-2 border-red-400 rounded-md p-4 space-y-3"
          >
            <div className="flex items-start justify-between gap-2">
              <div>
                <h4 className="text-sm font-bold text-red-900">
                  রসিদ #{reversingPayment.receiptNumber} ({formatTaka(reversingPayment.amount)}) রিভার্স নিশ্চিত করুন
                </h4>
                <p className="text-xs text-red-800 mt-0.5">
                  রিভার্সকারী শাখা:{' '}
                  <strong>
                    {activeBranch
                      ? `${activeBranch.branchCode} - ${activeBranch.name}`
                      : 'None'}
                  </strong>{' '}
                  • একবার রিভার্স করলে তা বাতিল করা যাবে না এবং রসিদ নম্বরটি সংরক্ষিত থাকবে।
                </p>
              </div>
              <button
                type="button"
                onClick={() => {
                  setReversingPayment(null);
                  setReversalError(null);
                }}
                className="text-xs font-semibold text-red-900 px-2 py-1 rounded hover:bg-red-100"
              >
                বাতিল করুন ✕
              </button>
            </div>

            {reversalError && (
              <AlertBanner
                type="error"
                message={reversalError}
                onDismiss={() => setReversalError(null)}
              />
            )}

            <div>
              <label className="block text-xs font-semibold text-red-900 mb-1">
                রিভার্স করার কারণ লিখুন (Mandatory Reason) *
              </label>
              <input
                type="text"
                autoFocus
                value={reversalReason}
                onChange={(e) => {
                  rotateReversalKey();
                  setReversalReason(e.target.value);
                }}
                placeholder="যেমন: ভুল টাকার পরিমাণ এন্ট্রি করা হয়েছিল"
                maxLength={500}
                className="w-full border border-red-300 bg-white rounded px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-red-700"
              />
            </div>

            <div className="flex items-center gap-2">
              <button
                type="submit"
                disabled={reversalSubmitting}
                className="px-4 py-2 bg-red-700 text-white text-xs font-bold rounded hover:bg-red-800 disabled:opacity-50"
              >
                {reversalSubmitting
                  ? 'রিভার্স হচ্ছে...'
                  : 'নিশ্চিত করুন ও Reverse করুন'}
              </button>
              <button
                type="button"
                disabled={reversalSubmitting}
                onClick={() => {
                  setReversingPayment(null);
                  setReversalError(null);
                }}
                className="px-3 py-2 bg-white text-slate-700 text-xs font-semibold border border-slate-300 rounded hover:bg-slate-50"
              >
                Cancel
              </button>
            </div>
          </form>
        )}

        {ledger.payments.length === 0 ? (
          <p className="text-sm text-slate-500 py-4">
            এই শিক্ষার্থীর এখনো কোনো পেমেন্ট রেকর্ড নেই।
          </p>
        ) : (
          <div className="overflow-x-auto border border-slate-200 rounded">
            <table className="min-w-full text-sm divide-y divide-slate-200">
              <thead className="bg-slate-100 text-xs font-semibold text-slate-700">
                <tr>
                  <th className="px-4 py-2.5 text-left">10-Digit Receipt</th>
                  <th className="px-4 py-2.5 text-right">Amount</th>
                  <th className="px-4 py-2.5 text-left">Collected Branch</th>
                  <th className="px-4 py-2.5 text-left">Received At (BDT / UTC+6)</th>
                  <th className="px-4 py-2.5 text-left">Status</th>
                  <th className="px-4 py-2.5 text-left">Action / Reversal Details</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100 bg-white">
                {ledger.payments.map((p) => (
                  <tr
                    key={p.id}
                    className={p.isReversed ? 'bg-red-50/40 text-slate-600' : ''}
                  >
                    <td className="px-4 py-3 font-mono font-bold text-slate-900 whitespace-nowrap">
                      {p.receiptNumber}
                    </td>
                    <td
                      className={`px-4 py-3 text-right font-mono font-bold whitespace-nowrap ${
                        p.isReversed ? 'line-through text-slate-500' : 'text-slate-900'
                      }`}
                    >
                      {formatTaka(p.amount)}
                    </td>
                    <td className="px-4 py-3">{p.branchName}</td>
                    <td className="px-4 py-3 text-xs whitespace-nowrap">
                      {formatDhakaDateTime(p.receivedAt)}
                    </td>
                    <td className="px-4 py-3 whitespace-nowrap">
                      {p.isReversed ? (
                        <span className="inline-block px-2 py-0.5 text-xs font-bold bg-red-100 text-red-800 rounded">
                          Reversed
                        </span>
                      ) : (
                        <span className="inline-block px-2 py-0.5 text-xs font-bold bg-emerald-100 text-emerald-800 rounded">
                          Active
                        </span>
                      )}
                    </td>
                    <td className="px-4 py-3">
                      {p.isReversed && p.reversal ? (
                        <div className="text-xs text-red-900 space-y-0.5">
                          <p>
                            <strong>কারণ:</strong> {p.reversal.reason}
                          </p>
                          <p className="text-red-800">
                            রিভার্স শাখা: <strong>{p.reversal.reversedByBranchName}</strong> •{' '}
                            {formatDhakaDateTime(p.reversal.reversedAt)}
                          </p>
                        </div>
                      ) : (
                        <button
                          type="button"
                          onClick={() => openReversalDialog(p)}
                          className="px-3 py-1 bg-white text-red-700 border border-red-300 text-xs font-semibold rounded hover:bg-red-50"
                        >
                          Reverse
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  );
}
