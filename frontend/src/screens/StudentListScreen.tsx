import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { api, extractErrorMessage } from '../api/client';
import type { StudentListItemDto } from '../api/types';
import { AlertBanner } from '../components/AlertBanner';
import { formatDhakaDateTime, formatTaka } from '../utils/dhakaTime';

interface StudentListScreenProps {
  onOpenStudentLedger: (studentId: string) => void;
  onGoToEnrollment: () => void;
}

export function StudentListScreen({
  onOpenStudentLedger,
  onGoToEnrollment,
}: StudentListScreenProps) {
  const [searchInput, setSearchInput] = useState('');
  const [appliedSearch, setAppliedSearch] = useState('');
  const [students, setStudents] = useState<StudentListItemDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  // Debounce live typing so search feels instant while avoiding excessive requests
  useEffect(() => {
    const timer = window.setTimeout(() => {
      setAppliedSearch(searchInput.trim());
    }, 250);
    return () => window.clearTimeout(timer);
  }, [searchInput]);

  const loadStudents = useCallback(async (query: string) => {
    setLoading(true);
    setError(null);
    try {
      const data = await api.getStudents(query);
      setStudents(data);
    } catch (err) {
      setError(extractErrorMessage(err));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadStudents(appliedSearch);
  }, [appliedSearch, loadStudents]);

  const handleSearchSubmit = (e: FormEvent) => {
    e.preventDefault();
    const q = searchInput.trim();
    setAppliedSearch(q);
    void loadStudents(q);
  };

  const handleClear = () => {
    setSearchInput('');
    setAppliedSearch('');
  };

  return (
    <div className="space-y-4">
      {/* Top Search & Actions Bar */}
      <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-4">
        <div className="flex flex-col md:flex-row md:items-center md:justify-between gap-3">
          <div>
            <h2 className="text-base font-bold text-slate-900">
              শিক্ষার্থী তালিকা (Student List &amp; Due Overview)
            </h2>
            <p className="text-xs text-slate-600">
              নাম বা মোবাইল নম্বর দিয়ে শিক্ষার্থী খুঁজুন এবং লেজার দেখুন বা টাকা জমা নিন।
            </p>
          </div>

          <form onSubmit={handleSearchSubmit} className="flex flex-wrap items-center gap-2">
            <input
              type="search"
              value={searchInput}
              onChange={(e) => setSearchInput(e.target.value)}
              placeholder="নাম বা মোবাইল দিয়ে খুঁজুন..."
              className="w-64 sm:w-72 border border-slate-300 rounded px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-slate-900"
            />
            <button
              type="submit"
              className="px-3.5 py-2 bg-slate-900 text-white text-sm font-semibold rounded hover:bg-slate-800"
            >
              খুঁজুন
            </button>
            {searchInput && (
              <button
                type="button"
                onClick={handleClear}
                className="px-3 py-2 bg-slate-100 text-slate-700 text-sm font-medium rounded border border-slate-300 hover:bg-slate-200"
              >
                Clear
              </button>
            )}
            <button
              type="button"
              onClick={() => void loadStudents(appliedSearch)}
              className="px-3 py-2 bg-white text-slate-700 text-sm font-medium rounded border border-slate-300 hover:bg-slate-50"
            >
              ↻ Refresh
            </button>
          </form>
        </div>
      </section>

      {error && (
        <AlertBanner type="error" message={error} onDismiss={() => setError(null)} />
      )}

      {/* Students Table */}
      <section className="bg-white border border-slate-200 rounded-lg shadow-sm overflow-hidden">
        {loading ? (
          <div className="p-8 text-center text-sm text-slate-600">
            শিক্ষার্থী তালিকা লোড হচ্ছে...
          </div>
        ) : students.length === 0 ? (
          <div className="p-8 text-center space-y-3">
            <p className="text-sm text-slate-600">
              {appliedSearch
                ? `"${appliedSearch}" দিয়ে কোনো শিক্ষার্থী পাওয়া যায়নি।`
                : 'এখনো কোনো শিক্ষার্থী ভর্তি করা হয়নি।'}
            </p>
            {!appliedSearch && (
              <button
                type="button"
                onClick={onGoToEnrollment}
                className="px-4 py-2 bg-slate-900 text-white text-sm font-semibold rounded hover:bg-slate-800"
              >
                + নতুন শিক্ষার্থী ভর্তি করুন
              </button>
            )}
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="min-w-full text-sm divide-y divide-slate-200">
              <thead className="bg-slate-100 text-xs font-semibold text-slate-700">
                <tr>
                  <th className="px-4 py-3 text-left">Student Name</th>
                  <th className="px-4 py-3 text-left">Mobile</th>
                  <th className="px-4 py-3 text-left">Enrolled Branch</th>
                  <th className="px-4 py-3 text-left">Program</th>
                  <th className="px-4 py-3 text-right">Total Payable</th>
                  <th className="px-4 py-3 text-right">মোট জমা (Paid)</th>
                  <th className="px-4 py-3 text-right">বাকি (Due)</th>
                  <th className="px-4 py-3 text-left">Enrolled At (BDT)</th>
                  <th className="px-4 py-3 text-right">Action</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100 bg-white">
                {students.map((s) => (
                  <tr key={s.id} className="hover:bg-slate-50">
                    <td className="px-4 py-3 font-semibold text-slate-900">{s.name}</td>
                    <td className="px-4 py-3 font-mono text-slate-700">{s.mobile}</td>
                    <td className="px-4 py-3 text-slate-700">{s.enrolledBranchName}</td>
                    <td className="px-4 py-3 text-slate-700">{s.programName}</td>
                    <td className="px-4 py-3 text-right font-mono font-medium">
                      {formatTaka(s.totalPayable)}
                    </td>
                    <td className="px-4 py-3 text-right font-mono text-emerald-700 font-semibold">
                      {formatTaka(s.totalPaid)}
                    </td>
                    <td className="px-4 py-3 text-right font-mono font-bold">
                      {s.due === 0 ? (
                        <span className="inline-block px-2 py-0.5 text-xs bg-emerald-100 text-emerald-800 rounded">
                          পরিশোধিত (৳ 0)
                        </span>
                      ) : (
                        <span className="text-red-700">{formatTaka(s.due)}</span>
                      )}
                    </td>
                    <td className="px-4 py-3 text-xs text-slate-600 whitespace-nowrap">
                      {formatDhakaDateTime(s.enrolledAt)}
                    </td>
                    <td className="px-4 py-3 text-right whitespace-nowrap">
                      <button
                        type="button"
                        onClick={() => onOpenStudentLedger(s.id)}
                        className="px-3 py-1.5 bg-slate-900 text-white text-xs font-semibold rounded hover:bg-slate-800"
                      >
                        Details / টাকা নাও →
                      </button>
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
