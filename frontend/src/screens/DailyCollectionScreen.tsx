import { useCallback, useEffect, useState } from 'react';
import { api, extractErrorMessage } from '../api/client';
import type { BranchDto, DailyCollectionReportDto } from '../api/types';
import { AlertBanner } from '../components/AlertBanner';
import {
  formatDhakaDateTime,
  formatTaka,
  getTodayDhakaDateString,
} from '../utils/dhakaTime';

interface DailyCollectionScreenProps {
  branches: BranchDto[];
  activeBranch: BranchDto | null;
  onOpenStudentLedger: (studentId: string) => void;
  onGoToSetup: () => void;
}

export function DailyCollectionScreen({
  branches,
  activeBranch,
  onOpenStudentLedger,
  onGoToSetup,
}: DailyCollectionScreenProps) {
  const [selectedBranchId, setSelectedBranchId] = useState<string>(
    activeBranch?.id ?? ''
  );
  const [selectedDate, setSelectedDate] = useState<string>(() =>
    getTodayDhakaDateString()
  );

  const [report, setReport] = useState<DailyCollectionReportDto | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Sync default branch when activeBranch becomes available
  useEffect(() => {
    if (!selectedBranchId && activeBranch) {
      setSelectedBranchId(activeBranch.id);
    } else if (
      selectedBranchId &&
      branches.length > 0 &&
      !branches.some((b) => b.id === selectedBranchId)
    ) {
      setSelectedBranchId(activeBranch?.id ?? branches[0].id);
    }
  }, [activeBranch, branches, selectedBranchId]);

  const loadReport = useCallback(async (branchId: string, date: string) => {
    if (!branchId || !date) return;
    setLoading(true);
    setError(null);
    try {
      const data = await api.getDailyCollections(branchId, date);
      setReport(data);
    } catch (err) {
      setError(extractErrorMessage(err));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (selectedBranchId && selectedDate) {
      void loadReport(selectedBranchId, selectedDate);
    }
  }, [selectedBranchId, selectedDate, loadReport]);

  if (branches.length === 0) {
    return (
      <div className="bg-white border border-amber-300 rounded-lg p-6 space-y-3">
        <h2 className="text-base font-bold text-slate-900">
          দৈনিক কালেকশন রিপোর্ট দেখতে প্রথমে একটি শাখা তৈরি করুন
        </h2>
        <button
          type="button"
          onClick={onGoToSetup}
          className="px-4 py-2 bg-slate-900 text-white text-sm font-semibold rounded hover:bg-slate-800"
        >
          Setup স্ক্রিনে যান →
        </button>
      </div>
    );
  }

  return (
    <div className="space-y-6">
      {/* Filter Bar */}
      <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-4">
        <div className="flex flex-col md:flex-row md:items-end md:justify-between gap-4">
          <div>
            <h2 className="text-base font-bold text-slate-900">
              দৈনিক কালেকশন রিপোর্ট (Daily Collection Report — Asia/Dhaka UTC+6)
            </h2>
            <p className="text-xs text-slate-600 mt-0.5">
              রাত ১২:০০টা থেকে ১১:৫৯:৫৯ (Asia/Dhaka) অনুযায়ী হিসাব। রিভার্সাল যেদিন করা হয় সেদিনের মূল পেমেন্ট শাখায় বিয়োগ হয়, তাই পুরনো দিনের রিপোর্ট কখনোই বদলায় না।
            </p>
          </div>

          <div className="flex flex-wrap items-end gap-3">
            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                শাখা (Branch)
              </label>
              <select
                value={selectedBranchId}
                onChange={(e) => setSelectedBranchId(e.target.value)}
                className="border border-slate-300 rounded px-3 py-2 text-sm bg-white focus:outline-none focus:ring-2 focus:ring-slate-900"
              >
                {branches.map((b) => (
                  <option key={b.id} value={b.id}>
                    {b.branchCode} - {b.name}
                  </option>
                ))}
              </select>
            </div>

            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                তারিখ (Dhaka Date)
              </label>
              <input
                type="date"
                value={selectedDate}
                onChange={(e) => setSelectedDate(e.target.value)}
                className="border border-slate-300 rounded px-3 py-2 text-sm font-mono bg-white focus:outline-none focus:ring-2 focus:ring-slate-900"
              />
            </div>

            <button
              type="button"
              onClick={() => setSelectedDate(getTodayDhakaDateString())}
              className="px-3 py-2 text-xs font-semibold bg-slate-100 text-slate-800 border border-slate-300 rounded hover:bg-slate-200"
            >
              আজ (Today BDT)
            </button>

            <button
              type="button"
              disabled={loading}
              onClick={() => void loadReport(selectedBranchId, selectedDate)}
              className="px-3.5 py-2 text-xs font-semibold bg-slate-900 text-white rounded hover:bg-slate-800 disabled:opacity-50"
            >
              {loading ? 'লোড হচ্ছে...' : '↻ Refresh'}
            </button>
          </div>
        </div>
      </section>

      {error && (
        <AlertBanner type="error" message={error} onDismiss={() => setError(null)} />
      )}

      {report && (
        <>
          {/* Summary Cards */}
          <section className="grid grid-cols-1 sm:grid-cols-3 gap-4">
            <div className="bg-white border border-slate-200 rounded-lg shadow-sm p-4">
              <p className="text-xs font-semibold text-slate-600 uppercase">
                মোট জমা (Gross Collection)
              </p>
              <p className="text-2xl font-extrabold font-mono text-slate-900 mt-1">
                {formatTaka(report.grossCollection)}
              </p>
              <p className="text-xs text-slate-500 mt-1">
                {report.paymentCount}টি পেমেন্ট ({report.date} • {report.timezone})
              </p>
            </div>

            <div className="bg-white border border-red-200 rounded-lg shadow-sm p-4">
              <p className="text-xs font-semibold text-red-700 uppercase">
                মোট রিভার্সাল (Total Reversals Today)
              </p>
              <p className="text-2xl font-extrabold font-mono text-red-700 mt-1">
                {report.totalReversals > 0
                  ? `-${formatTaka(report.totalReversals)}`
                  : formatTaka(0)}
              </p>
              <p className="text-xs text-slate-500 mt-1">
                {report.reversalCount}টি রিভার্সাল (এই শাখার মূল পেমেন্টের বিপরীতে)
              </p>
            </div>

            <div
              className={`rounded-lg shadow-sm p-4 border-2 ${
                report.netCollection < 0
                  ? 'bg-red-50 border-red-400'
                  : 'bg-emerald-50 border-emerald-400'
              }`}
            >
              <p
                className={`text-xs font-bold uppercase ${
                  report.netCollection < 0 ? 'text-red-800' : 'text-emerald-800'
                }`}
              >
                নিট কালেকশন (Net Collection)
              </p>
              <p
                className={`text-2xl font-extrabold font-mono mt-1 ${
                  report.netCollection < 0 ? 'text-red-800' : 'text-emerald-900'
                }`}
              >
                {formatTaka(report.netCollection)}
              </p>
              <p
                className={`text-xs mt-1 ${
                  report.netCollection < 0 ? 'text-red-700' : 'text-emerald-800'
                }`}
              >
                শাখা: {report.branchCode} - {report.branchName}
              </p>
            </div>
          </section>

          {/* Table 1: Payments Received on This Date */}
          <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-5 space-y-3">
            <div className="flex items-center justify-between">
              <h3 className="text-base font-bold text-slate-900">
                ১. এই তারিখে গৃহীত পেমেন্টসমূহ (Payments Received on {report.date})
              </h3>
              <span className="text-xs font-semibold text-slate-600">
                মোট {report.paymentCount}টি
              </span>
            </div>

            {report.payments.length === 0 ? (
              <p className="text-sm text-slate-500 py-3">
                এই তারিখে ({report.date}) উক্ত শাখায় কোনো পেমেন্ট গৃহীত হয়নি।
              </p>
            ) : (
              <div className="overflow-x-auto border border-slate-200 rounded">
                <table className="min-w-full text-sm divide-y divide-slate-200">
                  <thead className="bg-slate-100 text-xs font-semibold text-slate-700">
                    <tr>
                      <th className="px-4 py-2.5 text-left">Receipt #</th>
                      <th className="px-4 py-2.5 text-left">Student</th>
                      <th className="px-4 py-2.5 text-left">Mobile</th>
                      <th className="px-4 py-2.5 text-right">Amount</th>
                      <th className="px-4 py-2.5 text-left">Received Time (BDT / UTC+6)</th>
                      <th className="px-4 py-2.5 text-left">Current Status</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100 bg-white">
                    {report.payments.map((p) => (
                      <tr key={p.paymentId} className="hover:bg-slate-50">
                        <td className="px-4 py-2.5 font-mono font-bold text-slate-900">
                          {p.receiptNumber}
                        </td>
                        <td className="px-4 py-2.5">
                          <button
                            type="button"
                            onClick={() => onOpenStudentLedger(p.studentId)}
                            className="font-semibold text-slate-900 underline hover:text-emerald-700 text-left"
                          >
                            {p.studentName}
                          </button>
                        </td>
                        <td className="px-4 py-2.5 font-mono text-slate-700">
                          {p.studentMobile}
                        </td>
                        <td className="px-4 py-2.5 text-right font-mono font-semibold text-slate-900">
                          {formatTaka(p.amount)}
                        </td>
                        <td className="px-4 py-2.5 text-xs text-slate-600 whitespace-nowrap">
                          {formatDhakaDateTime(p.receivedAt)}
                        </td>
                        <td className="px-4 py-2.5">
                          {p.isReversed ? (
                            <span className="inline-block px-2 py-0.5 text-xs font-semibold bg-amber-100 text-amber-900 rounded">
                              Reversed (deducted on reversal date)
                            </span>
                          ) : (
                            <span className="inline-block px-2 py-0.5 text-xs font-semibold bg-emerald-100 text-emerald-800 rounded">
                              Active
                            </span>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>

          {/* Table 2: Reversals Processed on This Date */}
          <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-5 space-y-3">
            <div className="flex items-center justify-between">
              <h3 className="text-base font-bold text-slate-900">
                ২. এই তারিখে সম্পন্ন রিভার্সালসমূহ (Reversals Processed on {report.date})
              </h3>
              <span className="text-xs font-semibold text-red-700">
                মোট {report.reversalCount}টি
              </span>
            </div>

            {report.reversals.length === 0 ? (
              <p className="text-sm text-slate-500 py-3">
                এই তারিখে ({report.date}) উক্ত শাখার কোনো পেমেন্ট রিভার্স করা হয়নি।
              </p>
            ) : (
              <div className="overflow-x-auto border border-slate-200 rounded">
                <table className="min-w-full text-sm divide-y divide-slate-200">
                  <thead className="bg-red-50 text-xs font-semibold text-red-900">
                    <tr>
                      <th className="px-4 py-2.5 text-left">Receipt #</th>
                      <th className="px-4 py-2.5 text-left">Student</th>
                      <th className="px-4 py-2.5 text-right">Amount</th>
                      <th className="px-4 py-2.5 text-left">Original Received (BDT)</th>
                      <th className="px-4 py-2.5 text-left">Reversed Time (BDT)</th>
                      <th className="px-4 py-2.5 text-left">Reversed By Branch</th>
                      <th className="px-4 py-2.5 text-left">Reason</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100 bg-white">
                    {report.reversals.map((r) => (
                      <tr key={r.reversalId} className="hover:bg-red-50/30">
                        <td className="px-4 py-2.5 font-mono font-bold text-slate-900">
                          {r.receiptNumber}
                        </td>
                        <td className="px-4 py-2.5">
                          <button
                            type="button"
                            onClick={() => onOpenStudentLedger(r.studentId)}
                            className="font-semibold text-slate-900 underline hover:text-red-700 text-left"
                          >
                            {r.studentName}
                          </button>
                        </td>
                        <td className="px-4 py-2.5 text-right font-mono font-bold text-red-700">
                          -{formatTaka(r.amount)}
                        </td>
                        <td className="px-4 py-2.5 text-xs text-slate-600 whitespace-nowrap">
                          {formatDhakaDateTime(r.originalReceivedAt)}
                        </td>
                        <td className="px-4 py-2.5 text-xs text-slate-700 whitespace-nowrap">
                          {formatDhakaDateTime(r.reversedAt)}
                        </td>
                        <td className="px-4 py-2.5 text-slate-800 font-medium">
                          {r.reversedByBranchName}
                        </td>
                        <td className="px-4 py-2.5 text-slate-700">{r.reason}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>
        </>
      )}
    </div>
  );
}
