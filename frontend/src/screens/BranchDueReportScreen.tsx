import { useCallback, useEffect, useState } from 'react';
import { api, extractErrorMessage } from '../api/client';
import type { BranchDto, BranchDueReportDto } from '../api/types';
import { AlertBanner } from '../components/AlertBanner';
import { formatTaka } from '../utils/dhakaTime';

interface BranchDueReportScreenProps {
  branches: BranchDto[];
  activeBranch: BranchDto | null;
  onGoToSetup: () => void;
}

export function BranchDueReportScreen({
  branches,
  activeBranch,
  onGoToSetup,
}: BranchDueReportScreenProps) {
  const [selectedBranchId, setSelectedBranchId] = useState<string>(
    activeBranch?.id ?? ''
  );
  const [report, setReport] = useState<BranchDueReportDto | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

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

  const loadReport = useCallback(async (branchId: string) => {
    if (!branchId) return;
    setLoading(true);
    setError(null);
    try {
      const data = await api.getBranchDueReport(branchId);
      setReport(data);
    } catch (err) {
      setError(extractErrorMessage(err));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (selectedBranchId) {
      void loadReport(selectedBranchId);
    }
  }, [selectedBranchId, loadReport]);

  if (branches.length === 0) {
    return (
      <div className="bg-white border border-amber-300 rounded-lg p-6 space-y-3">
        <h2 className="text-base font-bold text-slate-900">
          শাখাভিত্তিক বকেয়া রিপোর্ট দেখতে প্রথমে একটি শাখা তৈরি করুন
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
      {/* Header & Branch Filter */}
      <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-4">
        <div className="flex flex-col md:flex-row md:items-end md:justify-between gap-4">
          <div>
            <h2 className="text-base font-bold text-slate-900">
              শাখাভিত্তিক প্রোগ্রাম বকেয়া রিপোর্ট (Branch Due Report by Program)
            </h2>
            <p className="text-xs text-slate-600 mt-0.5">
              নির্বাচিত শাখায় ভর্তি হওয়া সকল শিক্ষার্থীর প্রোগ্রাম অনুযায়ী মোট ফি, জমা ও বকেয়া (অন্য শাখায় দেওয়া পেমেন্টও জমা হিসেবে গণনা করা হয়েছে)।
            </p>
          </div>

          <div className="flex flex-wrap items-end gap-3">
            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                ভর্তির শাখা (Enrolled Branch)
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

            <button
              type="button"
              disabled={loading}
              onClick={() => void loadReport(selectedBranchId)}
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
          {/* Overall Branch Totals */}
          <section className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
            <div className="bg-white border border-slate-200 rounded-lg shadow-sm p-4">
              <p className="text-xs font-semibold text-slate-600 uppercase">
                মোট ভর্তি শিক্ষার্থী (Total Students)
              </p>
              <p className="text-2xl font-extrabold font-mono text-slate-900 mt-1">
                {report.totalStudents}
              </p>
              <p className="text-xs text-slate-500 mt-1">
                {report.branchCode} - {report.branchName}
              </p>
            </div>

            <div className="bg-white border border-slate-200 rounded-lg shadow-sm p-4">
              <p className="text-xs font-semibold text-slate-600 uppercase">
                মোট প্রদেয় (Total Payable)
              </p>
              <p className="text-2xl font-extrabold font-mono text-slate-900 mt-1">
                {formatTaka(report.totalPayable)}
              </p>
            </div>

            <div className="bg-emerald-50 border border-emerald-200 rounded-lg shadow-sm p-4">
              <p className="text-xs font-semibold text-emerald-800 uppercase">
                মোট আদায় (Total Paid)
              </p>
              <p className="text-2xl font-extrabold font-mono text-emerald-800 mt-1">
                {formatTaka(report.totalPaid)}
              </p>
            </div>

            <div className="bg-red-50 border-2 border-red-300 rounded-lg shadow-sm p-4">
              <p className="text-xs font-bold text-red-800 uppercase">
                মোট বকেয়া (Total Due)
              </p>
              <p className="text-2xl font-extrabold font-mono text-red-800 mt-1">
                {formatTaka(report.totalDue)}
              </p>
            </div>
          </section>

          {/* Program-wise Breakdown Table */}
          <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-5 space-y-3">
            <h3 className="text-base font-bold text-slate-900">
              প্রোগ্রাম অনুযায়ী বকেয়া বিভাজন (Program-wise Due Breakdown)
            </h3>

            {report.programs.length === 0 ? (
              <p className="text-sm text-slate-500 py-4">
                এই শাখায় এখনো কোনো শিক্ষার্থী ভর্তি হয়নি।
              </p>
            ) : (
              <div className="overflow-x-auto border border-slate-200 rounded">
                <table className="min-w-full text-sm divide-y divide-slate-200">
                  <thead className="bg-slate-100 text-xs font-semibold text-slate-700">
                    <tr>
                      <th className="px-4 py-2.5 text-left">Program Name</th>
                      <th className="px-4 py-2.5 text-right">Students</th>
                      <th className="px-4 py-2.5 text-right">Total Fee</th>
                      <th className="px-4 py-2.5 text-right">Total Discount</th>
                      <th className="px-4 py-2.5 text-right">Total Payable</th>
                      <th className="px-4 py-2.5 text-right">Total Paid</th>
                      <th className="px-4 py-2.5 text-right">Total Due</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100 bg-white">
                    {report.programs.map((prog) => (
                      <tr key={prog.programId} className="hover:bg-slate-50">
                        <td className="px-4 py-3 font-semibold text-slate-900">
                          {prog.programName}
                        </td>
                        <td className="px-4 py-3 text-right font-mono">
                          {prog.studentCount}
                        </td>
                        <td className="px-4 py-3 text-right font-mono">
                          {formatTaka(prog.totalFee)}
                        </td>
                        <td className="px-4 py-3 text-right font-mono text-amber-700">
                          -{formatTaka(prog.totalDiscount)}
                        </td>
                        <td className="px-4 py-3 text-right font-mono font-medium">
                          {formatTaka(prog.totalPayable)}
                        </td>
                        <td className="px-4 py-3 text-right font-mono text-emerald-700 font-semibold">
                          {formatTaka(prog.totalPaid)}
                        </td>
                        <td className="px-4 py-3 text-right font-mono font-bold text-red-700">
                          {formatTaka(prog.totalDue)}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                  <tfoot className="bg-slate-50 font-bold text-slate-900">
                    <tr>
                      <td className="px-4 py-2.5">সর্বমোট (Branch Total)</td>
                      <td className="px-4 py-2.5 text-right font-mono">
                        {report.totalStudents}
                      </td>
                      <td className="px-4 py-2.5 text-right font-mono">
                        {formatTaka(
                          report.programs.reduce((s, p) => s + p.totalFee, 0)
                        )}
                      </td>
                      <td className="px-4 py-2.5 text-right font-mono text-amber-700">
                        -
                        {formatTaka(
                          report.programs.reduce((s, p) => s + p.totalDiscount, 0)
                        )}
                      </td>
                      <td className="px-4 py-2.5 text-right font-mono">
                        {formatTaka(report.totalPayable)}
                      </td>
                      <td className="px-4 py-2.5 text-right font-mono text-emerald-800">
                        {formatTaka(report.totalPaid)}
                      </td>
                      <td className="px-4 py-2.5 text-right font-mono text-red-800">
                        {formatTaka(report.totalDue)}
                      </td>
                    </tr>
                  </tfoot>
                </table>
              </div>
            )}
          </section>
        </>
      )}
    </div>
  );
}
