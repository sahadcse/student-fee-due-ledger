import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import { api, extractErrorMessage } from '../api/client';
import type { BranchDto, EnrolledStudentDto, ProgramDto } from '../api/types';
import { AlertBanner } from '../components/AlertBanner';
import {
  formatDhakaDateTime,
  formatTaka,
  previewEnrollmentFees,
} from '../utils/dhakaTime';
import { generateIdempotencyKey } from '../utils/idempotency';

interface EnrollmentScreenProps {
  activeBranch: BranchDto | null;
  programs: ProgramDto[];
  onGoToSetup: () => void;
  onOpenStudentLedger: (studentId: string) => void;
}

export function EnrollmentScreen({
  activeBranch,
  programs,
  onGoToSetup,
  onOpenStudentLedger,
}: EnrollmentScreenProps) {
  const [name, setName] = useState('');
  const [mobile, setMobile] = useState('');
  const [programId, setProgramId] = useState('');
  const [selectedCourseIds, setSelectedCourseIds] = useState<string[]>([]);
  const [discountPercent, setDiscountPercent] = useState('0');

  const [isSubmitting, setIsSubmitting] = useState(false);
  const submittingRef = useRef(false);
  const idempotencyKeyRef = useRef<string>(generateIdempotencyKey());

  const [error, setError] = useState<string | null>(null);
  const [savedStudent, setSavedStudent] = useState<EnrolledStudentDto | null>(null);

  useEffect(() => {
    if (programs.length > 0 && !programs.some((p) => p.id === programId)) {
      setProgramId(programs[0].id);
      setSelectedCourseIds([]);
    }
  }, [programs, programId]);

  const rotateIdempotencyKey = () => {
    idempotencyKeyRef.current = generateIdempotencyKey();
  };

  // Rotate idempotency key whenever active branch changes so a new target branch gets a fresh key
  useEffect(() => {
    rotateIdempotencyKey();
  }, [activeBranch?.id]);

  const selectedProgram = useMemo(
    () => programs.find((p) => p.id === programId) ?? null,
    [programs, programId]
  );

  const selectedCourses = useMemo(() => {
    if (!selectedProgram) return [];
    const set = new Set(selectedCourseIds);
    return selectedProgram.courses.filter((c) => set.has(c.id));
  }, [selectedProgram, selectedCourseIds]);

  const parsedDiscount = Number(discountPercent);
  const preview = useMemo(
    () =>
      previewEnrollmentFees(
        selectedCourses,
        Number.isFinite(parsedDiscount) ? parsedDiscount : 0
      ),
    [selectedCourses, parsedDiscount]
  );

  const toggleCourse = (courseId: string) => {
    rotateIdempotencyKey();
    setSelectedCourseIds((prev) =>
      prev.includes(courseId) ? prev.filter((id) => id !== courseId) : [...prev, courseId]
    );
  };

  const handleSelectAllCourses = () => {
    if (!selectedProgram) return;
    rotateIdempotencyKey();
    if (selectedCourseIds.length === selectedProgram.courses.length) {
      setSelectedCourseIds([]);
    } else {
      setSelectedCourseIds(selectedProgram.courses.map((c) => c.id));
    }
  };

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    if (submittingRef.current) return;

    if (!activeBranch) {
      setError('ভর্তি করার আগে উপরে একটি Active Branch নির্বাচন বা Setup ট্যাব থেকে তৈরি করুন।');
      return;
    }

    const trimmedName = name.trim();
    const trimmedMobile = mobile.trim();
    if (!trimmedName) {
      setError('শিক্ষার্থীর নাম আবশ্যক (Student name is required).');
      return;
    }
    if (!trimmedMobile) {
      setError('মোবাইল নম্বর আবশ্যক (Mobile number is required).');
      return;
    }
    if (!programId) {
      setError('একটি প্রোগ্রাম নির্বাচন করুন (Please select a program).');
      return;
    }
    if (selectedCourseIds.length === 0) {
      setError('কমপক্ষে একটি কোর্স নির্বাচন করুন (Select at least one course).');
      return;
    }

    const discountRaw = discountPercent.trim() === '' ? '0' : discountPercent.trim();
    const discountNum = Number(discountRaw);
    if (!Number.isFinite(discountNum) || discountNum < 0 || discountNum > 100) {
      setError('ডিসকাউন্ট অবশ্যই ০ থেকে ১০০%-এর মধ্যে হতে হবে।');
      return;
    }
    if (!/^\d+(\.\d{1,2})?$/.test(discountRaw)) {
      setError('ডিসকাউন্টে দশমিকের পর সর্বোচ্চ ২ ঘর দেওয়া যাবে (যেমন 12.50)।');
      return;
    }

    submittingRef.current = true;
    setIsSubmitting(true);
    setError(null);

    try {
      const enrolled = await api.enrollStudent(
        {
          branchId: activeBranch.id,
          programId,
          courseIds: selectedCourseIds,
          name: trimmedName,
          mobile: trimmedMobile,
          discountPercent: discountNum,
        },
        idempotencyKeyRef.current
      );

      // Rotate key ONLY after a successful enrollment
      rotateIdempotencyKey();
      setSavedStudent(enrolled);
      setName('');
      setMobile('');
      setSelectedCourseIds([]);
      setDiscountPercent('0');
    } catch (err) {
      setError(extractErrorMessage(err));
    } finally {
      submittingRef.current = false;
      setIsSubmitting(false);
    }
  };

  if (!activeBranch || programs.length === 0) {
    return (
      <div className="bg-white border border-amber-300 rounded-lg p-6 space-y-3">
        <h2 className="text-base font-bold text-slate-900">
          ভর্তি শুরু করার আগে শাখা ও প্রোগ্রাম সেটআপ প্রয়োজন
        </h2>
        <p className="text-sm text-slate-700">
          {!activeBranch && 'কোনো শাখা (Branch) পাওয়া যায়নি। '}
          {programs.length === 0 && 'কোনো প্রোগ্রাম বা কোর্স তৈরি করা হয়নি। '}
          অনুগ্রহ করে প্রথমে Setup ট্যাব থেকে শাখা ও প্রোগ্রাম তৈরি করুন।
        </p>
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
      {/* Authoritative Saved Enrollment Summary Card */}
      {savedStudent && (
        <section className="bg-emerald-50 border-2 border-emerald-400 rounded-lg shadow-sm p-5 space-y-4">
          <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3">
            <div>
              <span className="inline-block px-2.5 py-0.5 text-xs font-bold uppercase bg-emerald-700 text-white rounded mb-1">
                ভর্তি সম্পন্ন হয়েছে (Enrollment Saved)
              </span>
              <h2 className="text-lg font-bold text-slate-900">
                {savedStudent.name} ({savedStudent.mobile})
              </h2>
              <p className="text-xs text-slate-700">
                শাখা: <strong>{savedStudent.enrolledBranchName}</strong> • প্রোগ্রাম:{' '}
                <strong>{savedStudent.programName}</strong> • ডিসকাউন্ট:{' '}
                <strong>{savedStudent.discountPercent}%</strong> • সময়:{' '}
                {formatDhakaDateTime(savedStudent.enrolledAt, true)}
              </p>
            </div>
            <div className="flex items-center gap-2">
              <button
                type="button"
                onClick={() => onOpenStudentLedger(savedStudent.id)}
                className="px-4 py-2.5 bg-emerald-700 text-white text-sm font-bold rounded shadow-sm hover:bg-emerald-800"
              >
                Go to Student Ledger / টাকা নাও →
              </button>
              <button
                type="button"
                onClick={() => setSavedStudent(null)}
                className="px-3 py-2 text-xs font-semibold text-slate-700 bg-white border border-slate-300 rounded hover:bg-slate-50"
              >
                বন্ধ করুন
              </button>
            </div>
          </div>

          <div className="overflow-x-auto bg-white border border-emerald-200 rounded">
            <table className="min-w-full text-sm divide-y divide-slate-200">
              <thead className="bg-slate-100 text-xs font-semibold text-slate-700">
                <tr>
                  <th className="px-4 py-2 text-left">Course (Immutable Snapshot)</th>
                  <th className="px-4 py-2 text-right">Fee</th>
                  <th className="px-4 py-2 text-right">Allocated Discount</th>
                  <th className="px-4 py-2 text-right">Payable</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {savedStudent.courses.map((c) => (
                  <tr key={c.courseId}>
                    <td className="px-4 py-2 font-medium text-slate-900">{c.courseName}</td>
                    <td className="px-4 py-2 text-right font-mono">{formatTaka(c.fee)}</td>
                    <td className="px-4 py-2 text-right font-mono text-amber-700">
                      -{formatTaka(c.discount)}
                    </td>
                    <td className="px-4 py-2 text-right font-mono font-semibold">
                      {formatTaka(c.payable)}
                    </td>
                  </tr>
                ))}
              </tbody>
              <tfoot className="bg-slate-50 font-bold text-slate-900">
                <tr>
                  <td className="px-4 py-2.5">মোট হিসাব (Authoritative Totals)</td>
                  <td className="px-4 py-2.5 text-right font-mono">
                    {formatTaka(savedStudent.totalFee)}
                  </td>
                  <td className="px-4 py-2.5 text-right font-mono text-amber-700">
                    -{formatTaka(savedStudent.totalDiscount)}
                  </td>
                  <td className="px-4 py-2.5 text-right font-mono text-emerald-800">
                    {formatTaka(savedStudent.totalPayable)} (Due: {formatTaka(savedStudent.due)})
                  </td>
                </tr>
              </tfoot>
            </table>
          </div>
        </section>
      )}

      {/* Enrollment Form + Live Fee Preview */}
      <div className="grid grid-cols-1 lg:grid-cols-3 gap-6">
        <form
          onSubmit={handleSubmit}
          className="lg:col-span-2 bg-white border border-slate-200 rounded-lg shadow-sm p-5 space-y-4"
        >
          <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 pb-3 border-b border-slate-200">
            <div>
              <h2 className="text-base font-bold text-slate-900">
                নতুন শিক্ষার্থী ভর্তি ফর্ম (Student Enrollment)
              </h2>
              <p className="text-xs text-slate-600 mt-0.5">
                কোর্স ফি ভর্তির মুহূর্তে স্ন্যাপশট হিসেবে সংরক্ষিত হবে (.5 অর্ধেক রাউন্ডিং সবসময় উপরে)।
              </p>
            </div>
            <div className="px-3 py-1.5 bg-slate-900 text-white rounded text-xs font-semibold">
              ভর্তির শাখা: {activeBranch.branchCode} - {activeBranch.name}
            </div>
          </div>

          {error && (
            <AlertBanner type="error" message={error} onDismiss={() => setError(null)} />
          )}

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                শিক্ষার্থীর নাম (Student Name) *
              </label>
              <input
                type="text"
                value={name}
                onChange={(e) => {
                  rotateIdempotencyKey();
                  setName(e.target.value);
                }}
                placeholder="যেমন: তানভীর আহমেদ"
                maxLength={200}
                className="w-full border border-slate-300 rounded px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-slate-900"
              />
            </div>

            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                মোবাইল নম্বর (Mobile Number) *
              </label>
              <input
                type="tel"
                value={mobile}
                onChange={(e) => {
                  rotateIdempotencyKey();
                  setMobile(e.target.value);
                }}
                placeholder="যেমন: 01712345678"
                maxLength={20}
                className="w-full border border-slate-300 rounded px-3 py-2 text-sm font-mono focus:outline-none focus:ring-2 focus:ring-slate-900"
              />
            </div>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                প্রোগ্রাম নির্বাচন করুন (Program) *
              </label>
              <select
                value={programId}
                onChange={(e) => {
                  rotateIdempotencyKey();
                  setProgramId(e.target.value);
                  setSelectedCourseIds([]);
                }}
                className="w-full border border-slate-300 rounded px-3 py-2 text-sm bg-white focus:outline-none focus:ring-2 focus:ring-slate-900"
              >
                {programs.map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.name} ({p.courses.length} courses)
                  </option>
                ))}
              </select>
            </div>

            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                ডিসকাউন্ট % (Discount 0–100%, সর্বোচ্চ ২ দশমিক)
              </label>
              <input
                type="number"
                min={0}
                max={100}
                step="0.01"
                value={discountPercent}
                onChange={(e) => {
                  rotateIdempotencyKey();
                  setDiscountPercent(e.target.value);
                }}
                className="w-full border border-slate-300 rounded px-3 py-2 text-sm font-mono focus:outline-none focus:ring-2 focus:ring-slate-900"
              />
            </div>
          </div>

          {/* Course checkboxes */}
          <div>
            <div className="flex items-center justify-between mb-2">
              <label className="text-xs font-semibold text-slate-700">
                কোর্স নির্বাচন করুন (Select Courses) *
              </label>
              {selectedProgram && selectedProgram.courses.length > 0 && (
                <button
                  type="button"
                  onClick={handleSelectAllCourses}
                  className="text-xs font-semibold text-slate-700 underline hover:text-slate-900"
                >
                  {selectedCourseIds.length === selectedProgram.courses.length
                    ? 'সব বাতিল করুন (Clear All)'
                    : 'সব কোর্স নির্বাচন করুন (Select All)'}
                </button>
              )}
            </div>

            {!selectedProgram || selectedProgram.courses.length === 0 ? (
              <p className="text-xs text-slate-500">এই প্রোগ্রামে কোনো কোর্স নেই।</p>
            ) : (
              <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
                {selectedProgram.courses.map((course) => {
                  const checked = selectedCourseIds.includes(course.id);
                  return (
                    <label
                      key={course.id}
                      className={`flex items-center justify-between p-3 rounded border cursor-pointer transition ${
                        checked
                          ? 'bg-slate-900 text-white border-slate-900'
                          : 'bg-slate-50 text-slate-900 border-slate-300 hover:bg-slate-100'
                      }`}
                    >
                      <div className="flex items-center gap-2.5">
                        <input
                          type="checkbox"
                          checked={checked}
                          onChange={() => toggleCourse(course.id)}
                          className="h-4 w-4 accent-emerald-500"
                        />
                        <span className="text-sm font-medium">{course.name}</span>
                      </div>
                      <span className="text-sm font-mono font-bold">
                        {formatTaka(course.currentFee)}
                      </span>
                    </label>
                  );
                })}
              </div>
            )}
          </div>

          <div className="pt-2">
            <button
              type="submit"
              disabled={isSubmitting}
              className="w-full sm:w-auto px-6 py-2.5 bg-slate-900 text-white text-sm font-bold rounded hover:bg-slate-800 disabled:opacity-50"
            >
              {isSubmitting ? 'ভর্তি সংরক্ষণ হচ্ছে...' : 'ভর্তি সম্পন্ন করুন (Save Enrollment)'}
            </button>
          </div>
        </form>

        {/* Live Fee Calculation Preview */}
        <aside className="bg-white border border-slate-200 rounded-lg shadow-sm p-5 space-y-4 h-fit">
          <div>
            <h3 className="text-sm font-bold text-slate-900">
              ফি হিসাব প্রিভিউ (Live Fee Breakdown)
            </h3>
            <p className="text-xs text-slate-500 mt-0.5">
              Half-Up Rounding (.5 → 1) ও Penny Allocation অনুযায়ী হিসাব।
            </p>
          </div>

          {preview.courses.length === 0 ? (
            <p className="text-xs text-slate-500 py-4">
              ফি প্রিভিউ দেখতে বাম পাশ থেকে কোর্স নির্বাচন করুন।
            </p>
          ) : (
            <div className="space-y-3">
              <div className="divide-y divide-slate-100 border border-slate-200 rounded">
                {preview.courses.map((c) => (
                  <div key={c.courseId} className="px-3 py-2 text-xs flex justify-between gap-2">
                    <div>
                      <p className="font-semibold text-slate-800">{c.courseName}</p>
                      <p className="text-slate-500">
                        ফি {formatTaka(c.fee)} − ছাড় {formatTaka(c.discount)}
                      </p>
                    </div>
                    <span className="font-mono font-bold text-slate-900 self-center">
                      {formatTaka(c.payable)}
                    </span>
                  </div>
                ))}
              </div>

              <div className="bg-slate-50 border border-slate-200 rounded p-3 space-y-1.5 text-sm">
                <div className="flex justify-between text-slate-700">
                  <span>মোট ফি (Total Fee)</span>
                  <span className="font-mono font-semibold">
                    {formatTaka(preview.totalFee)}
                  </span>
                </div>
                <div className="flex justify-between text-amber-700">
                  <span>মোট ছাড় (Total Discount)</span>
                  <span className="font-mono font-semibold">
                    -{formatTaka(preview.totalDiscount)}
                  </span>
                </div>
                <div className="flex justify-between pt-1.5 border-t border-slate-300 font-bold text-slate-900 text-base">
                  <span>প্রদেয় ফি (Total Payable)</span>
                  <span className="font-mono">{formatTaka(preview.totalPayable)}</span>
                </div>
              </div>
            </div>
          )}
        </aside>
      </div>
    </div>
  );
}
