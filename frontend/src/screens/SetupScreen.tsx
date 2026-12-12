import { useEffect, useRef, useState, type FormEvent } from 'react';
import { api, extractErrorMessage } from '../api/client';
import type { BranchDto, CourseDto, ProgramDto } from '../api/types';
import { AlertBanner } from '../components/AlertBanner';
import { formatDhakaDateTime, formatTaka } from '../utils/dhakaTime';

interface SetupScreenProps {
  branches: BranchDto[];
  programs: ProgramDto[];
  onBranchesChanged: (newlyCreatedId?: string) => Promise<void>;
  onProgramsChanged: () => Promise<void>;
}

interface DraftCourse {
  key: number;
  name: string;
  fee: string;
}

export function SetupScreen({
  branches,
  programs,
  onBranchesChanged,
  onProgramsChanged,
}: SetupScreenProps) {
  // Branch creation state
  const [branchName, setBranchName] = useState('');
  const [branchCode, setBranchCode] = useState('');
  const [branchSubmitting, setBranchSubmitting] = useState(false);
  const branchLockRef = useRef(false);
  const [branchError, setBranchError] = useState<string | null>(null);
  const [branchSuccess, setBranchSuccess] = useState<string | null>(null);

  // Program creation state
  const nextCourseKeyRef = useRef(2);
  const [programName, setProgramName] = useState('');
  const [draftCourses, setDraftCourses] = useState<DraftCourse[]>([
    { key: 1, name: '', fee: '' },
  ]);
  const [programSubmitting, setProgramSubmitting] = useState(false);
  const programLockRef = useRef(false);
  const [programError, setProgramError] = useState<string | null>(null);
  const [programSuccess, setProgramSuccess] = useState<string | null>(null);

  // Inline course fee editor state
  const [feeInputs, setFeeInputs] = useState<Record<string, string>>({});
  const [savingCourseId, setSavingCourseId] = useState<string | null>(null);
  const courseLockRef = useRef<Record<string, boolean>>({});
  const [courseError, setCourseError] = useState<string | null>(null);
  const [courseSuccess, setCourseSuccess] = useState<string | null>(null);

  useEffect(() => {
    setFeeInputs((prev) => {
      const next: Record<string, string> = {};
      for (const p of programs) {
        for (const c of p.courses) {
          next[c.id] = prev[c.id] ?? String(c.currentFee);
        }
      }
      return next;
    });
  }, [programs]);

  const handleCreateBranch = async (e: FormEvent) => {
    e.preventDefault();
    if (branchLockRef.current) return;

    const trimmedName = branchName.trim();
    const trimmedCode = branchCode.trim();

    if (!trimmedName) {
      setBranchError('শাখার নাম আবশ্যক (Branch name is required).');
      return;
    }
    if (trimmedCode && (!/^\d{3}$/.test(trimmedCode) || trimmedCode === '000')) {
      setBranchError('Branch Code অবশ্যই ৩ সংখ্যার হতে হবে (001–999) অথবা ফাঁকা রাখুন।');
      return;
    }

    branchLockRef.current = true;
    setBranchSubmitting(true);
    setBranchError(null);
    setBranchSuccess(null);

    try {
      const created = await api.createBranch({
        name: trimmedName,
        branchCode: trimmedCode || undefined,
      });
      setBranchName('');
      setBranchCode('');
      setBranchSuccess(
        `নতুন শাখা তৈরি হয়েছে: ${created.branchCode} - ${created.name}`
      );
      await onBranchesChanged(created.id);
    } catch (err) {
      setBranchError(extractErrorMessage(err));
    } finally {
      branchLockRef.current = false;
      setBranchSubmitting(false);
    }
  };

  const handleAddDraftCourse = () => {
    const key = nextCourseKeyRef.current++;
    setDraftCourses((prev) => [...prev, { key, name: '', fee: '' }]);
  };

  const handleRemoveDraftCourse = (key: number) => {
    setDraftCourses((prev) => (prev.length > 1 ? prev.filter((c) => c.key !== key) : prev));
  };

  const handleCreateProgram = async (e: FormEvent) => {
    e.preventDefault();
    if (programLockRef.current) return;

    const trimmedProgram = programName.trim();
    if (!trimmedProgram) {
      setProgramError('প্রোগ্রামের নাম আবশ্যক (Program name is required).');
      return;
    }

    const parsedCourses: { name: string; fee: number }[] = [];
    for (const c of draftCourses) {
      const cName = c.name.trim();
      const feeNum = Number(c.fee);
      if (!cName) {
        setProgramError('প্রতিটি কোর্সের নাম লিখুন (Every course must have a name).');
        return;
      }
      if (!Number.isInteger(feeNum) || feeNum <= 0) {
        setProgramError(
          `কোর্স "${cName}"-এর ফি অবশ্যই পূর্ণসংখ্যা (কমপক্ষে ১ টাকা) হতে হবে।`
        );
        return;
      }
      parsedCourses.push({ name: cName, fee: feeNum });
    }

    programLockRef.current = true;
    setProgramSubmitting(true);
    setProgramError(null);
    setProgramSuccess(null);

    try {
      const created = await api.createProgram({
        name: trimmedProgram,
        courses: parsedCourses,
      });
      setProgramName('');
      setDraftCourses([{ key: nextCourseKeyRef.current++, name: '', fee: '' }]);
      setProgramSuccess(
        `প্রোগ্রাম "${created.name}" (${created.courses.length}টি কোর্সসহ) সফলভাবে তৈরি হয়েছে।`
      );
      await onProgramsChanged();
    } catch (err) {
      setProgramError(extractErrorMessage(err));
    } finally {
      programLockRef.current = false;
      setProgramSubmitting(false);
    }
  };

  const handleUpdateCourseFee = async (course: CourseDto) => {
    if (courseLockRef.current[course.id]) return;

    const raw = (feeInputs[course.id] ?? '').trim();
    const parsedFee = Number(raw);
    if (!raw || !Number.isInteger(parsedFee) || parsedFee <= 0) {
      setCourseError(
        `কোর্স "${course.name}"-এর নতুন ফি অবশ্যই ধনাত্মক পূর্ণসংখ্যা (Taka) হতে হবে।`
      );
      return;
    }

    courseLockRef.current[course.id] = true;
    setSavingCourseId(course.id);
    setCourseError(null);
    setCourseSuccess(null);

    try {
      const updated = await api.updateCourseFee(course.id, parsedFee);
      setFeeInputs((prev) => ({ ...prev, [course.id]: String(updated.currentFee) }));
      setCourseSuccess(
        `কোর্স "${updated.name}"-এর বর্তমান ফি ${formatTaka(updated.currentFee)}-এ আপডেট হয়েছে। পূর্বে ভর্তি হওয়া শিক্ষার্থীদের ফি ও বাকি অপরিবর্তিত থাকবে (Existing enrolled students' fee snapshots remain unchanged).`
      );
      await onProgramsChanged();
    } catch (err) {
      setCourseError(extractErrorMessage(err));
    } finally {
      courseLockRef.current[course.id] = false;
      setSavingCourseId(null);
    }
  };

  return (
    <div className="space-y-8">
      {/* Top 2-column creation forms */}
      <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
        {/* 1. Create Branch Form */}
        <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-5 space-y-4">
          <div>
            <h2 className="text-base font-bold text-slate-900">
              ১. নতুন শাখা তৈরি করুন (Create Branch)
            </h2>
            <p className="text-xs text-slate-600 mt-0.5">
              শাখার ৩ সংখ্যার কোড রসিদ নম্বরের প্রথম ৩ ডিজিট হিসেবে ব্যবহৃত হবে (যেমন 101 → 1010000001)।
            </p>
          </div>

          {branchError && (
            <AlertBanner
              type="error"
              message={branchError}
              onDismiss={() => setBranchError(null)}
            />
          )}
          {branchSuccess && (
            <AlertBanner
              type="success"
              message={branchSuccess}
              onDismiss={() => setBranchSuccess(null)}
            />
          )}

          <form onSubmit={handleCreateBranch} className="space-y-3">
            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                শাখার নাম (Branch Name) *
              </label>
              <input
                type="text"
                value={branchName}
                onChange={(e) => setBranchName(e.target.value)}
                placeholder="যেমন: Uttara Branch"
                maxLength={150}
                className="w-full border border-slate-300 rounded px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-slate-900"
              />
            </div>

            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                শাখা কোড (3-Digit Branch Code — ঐচ্ছিক)
              </label>
              <input
                type="text"
                inputMode="numeric"
                maxLength={3}
                value={branchCode}
                onChange={(e) => setBranchCode(e.target.value)}
                placeholder="ফাঁকা রাখলে স্বয়ংক্রিয়ভাবে 101, 102... তৈরি হবে"
                className="w-full border border-slate-300 rounded px-3 py-2 text-sm font-mono focus:outline-none focus:ring-2 focus:ring-slate-900"
              />
            </div>

            <button
              type="submit"
              disabled={branchSubmitting}
              className="px-4 py-2 bg-slate-900 text-white text-sm font-semibold rounded hover:bg-slate-800 disabled:opacity-50"
            >
              {branchSubmitting ? 'সংরক্ষণ হচ্ছে...' : '+ শাখা সংরক্ষণ করুন (Save Branch)'}
            </button>
          </form>

          {/* Existing Branches Table */}
          <div className="pt-3 border-t border-slate-200">
            <h3 className="text-xs font-bold uppercase tracking-wider text-slate-500 mb-2">
              সকল শাখা ({branches.length})
            </h3>
            {branches.length === 0 ? (
              <p className="text-xs text-slate-500 py-2">এখনো কোনো শাখা তৈরি করা হয়নি।</p>
            ) : (
              <div className="overflow-x-auto border border-slate-200 rounded">
                <table className="min-w-full text-xs divide-y divide-slate-200">
                  <thead className="bg-slate-100 text-slate-700 font-semibold">
                    <tr>
                      <th className="px-3 py-2 text-left">Code</th>
                      <th className="px-3 py-2 text-left">Branch Name</th>
                      <th className="px-3 py-2 text-left">Created At (BDT)</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100 bg-white">
                    {branches.map((b) => (
                      <tr key={b.id}>
                        <td className="px-3 py-2 font-mono font-bold text-slate-900">
                          {b.branchCode}
                        </td>
                        <td className="px-3 py-2 font-medium text-slate-800">{b.name}</td>
                        <td className="px-3 py-2 text-slate-600">
                          {formatDhakaDateTime(b.createdAt)}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </section>

        {/* 2. Create Program with Courses Form */}
        <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-5 space-y-4">
          <div>
            <h2 className="text-base font-bold text-slate-900">
              ২. নতুন প্রোগ্রাম ও কোর্স তৈরি করুন (Create Program &amp; Courses)
            </h2>
            <p className="text-xs text-slate-600 mt-0.5">
              একটি প্রোগ্রামের অধীনে এক বা একাধিক কোর্স এবং তাদের বর্তমান ফি (পূর্ণ টাকায়) যোগ করুন।
            </p>
          </div>

          {programError && (
            <AlertBanner
              type="error"
              message={programError}
              onDismiss={() => setProgramError(null)}
            />
          )}
          {programSuccess && (
            <AlertBanner
              type="success"
              message={programSuccess}
              onDismiss={() => setProgramSuccess(null)}
            />
          )}

          <form onSubmit={handleCreateProgram} className="space-y-4">
            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                প্রোগ্রামের নাম (Program Name) *
              </label>
              <input
                type="text"
                value={programName}
                onChange={(e) => setProgramName(e.target.value)}
                placeholder="যেমন: HSC 2027 Science Academic"
                maxLength={200}
                className="w-full border border-slate-300 rounded px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-slate-900"
              />
            </div>

            <div className="space-y-2">
              <div className="flex items-center justify-between">
                <span className="text-xs font-semibold text-slate-700">
                  কোর্সসমূহ (Courses &amp; Fee in BDT) *
                </span>
                <button
                  type="button"
                  onClick={handleAddDraftCourse}
                  className="text-xs font-semibold px-2.5 py-1 rounded bg-slate-100 text-slate-800 hover:bg-slate-200 border border-slate-300"
                >
                  + Add Course
                </button>
              </div>

              {draftCourses.map((course, idx) => (
                <div key={course.key} className="flex items-center gap-2">
                  <input
                    type="text"
                    value={course.name}
                    onChange={(e) =>
                      setDraftCourses((prev) =>
                        prev.map((item) =>
                          item.key === course.key ? { ...item, name: e.target.value } : item
                        )
                      )
                    }
                    placeholder={`Course #${idx + 1} Name (e.g. Physics)`}
                    maxLength={200}
                    className="flex-1 border border-slate-300 rounded px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-slate-900"
                  />
                  <input
                    type="number"
                    min={1}
                    step={1}
                    value={course.fee}
                    onChange={(e) =>
                      setDraftCourses((prev) =>
                        prev.map((item) =>
                          item.key === course.key ? { ...item, fee: e.target.value } : item
                        )
                      )
                    }
                    placeholder="Fee (৳)"
                    className="w-32 border border-slate-300 rounded px-3 py-2 text-sm font-mono focus:outline-none focus:ring-2 focus:ring-slate-900"
                  />
                  {draftCourses.length > 1 && (
                    <button
                      type="button"
                      onClick={() => handleRemoveDraftCourse(course.key)}
                      className="px-2.5 py-2 text-xs font-semibold text-red-700 bg-red-50 border border-red-200 rounded hover:bg-red-100"
                    >
                      Remove
                    </button>
                  )}
                </div>
              ))}
            </div>

            <button
              type="submit"
              disabled={programSubmitting}
              className="px-4 py-2 bg-slate-900 text-white text-sm font-semibold rounded hover:bg-slate-800 disabled:opacity-50"
            >
              {programSubmitting
                ? 'সংরক্ষণ হচ্ছে...'
                : '+ প্রোগ্রাম সংরক্ষণ করুন (Save Program)'}
            </button>
          </form>
        </section>
      </div>

      {/* 3. Programs & Course Fee Management Table */}
      <section className="bg-white border border-slate-200 rounded-lg shadow-sm p-5 space-y-4">
        <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2">
          <div>
            <h2 className="text-base font-bold text-slate-900">
              ৩. প্রোগ্রাম ও কোর্স ফি ব্যবস্থাপনা (Programs &amp; Course Fee Management)
            </h2>
            <p className="text-xs text-slate-600 mt-0.5">
              কোর্সের ফি পরিবর্তন করলে তা শুধুমাত্র নতুন ভর্তির ক্ষেত্রে প্রযোজ্য হবে; আগে ভর্তি হওয়া শিক্ষার্থীদের হিসাব কখনোই বদলাবে না।
            </p>
          </div>
        </div>

        {courseError && (
          <AlertBanner
            type="error"
            message={courseError}
            onDismiss={() => setCourseError(null)}
          />
        )}
        {courseSuccess && (
          <AlertBanner
            type="success"
            message={courseSuccess}
            onDismiss={() => setCourseSuccess(null)}
          />
        )}

        {programs.length === 0 ? (
          <p className="text-sm text-slate-500 py-4">
            এখনো কোনো প্রোগ্রাম তৈরি করা হয়নি। উপরের ফর্ম থেকে একটি প্রোগ্রাম যোগ করুন।
          </p>
        ) : (
          <div className="space-y-4">
            {programs.map((program) => (
              <div
                key={program.id}
                className="border border-slate-200 rounded-md overflow-hidden"
              >
                <div className="bg-slate-100 px-4 py-2.5 flex items-center justify-between border-b border-slate-200">
                  <span className="font-bold text-sm text-slate-900">{program.name}</span>
                  <span className="text-xs text-slate-600">
                    {program.courses.length} courses • Created{' '}
                    {formatDhakaDateTime(program.createdAt)}
                  </span>
                </div>
                <div className="overflow-x-auto">
                  <table className="min-w-full text-sm divide-y divide-slate-200">
                    <thead className="bg-slate-50 text-xs text-slate-600 font-semibold">
                      <tr>
                        <th className="px-4 py-2 text-left">Course Name</th>
                        <th className="px-4 py-2 text-right">Current Fee</th>
                        <th className="px-4 py-2 text-left">Last Updated (BDT / UTC+6)</th>
                        <th className="px-4 py-2 text-right">Update Current Fee (৳)</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-slate-100 bg-white">
                      {program.courses.map((course) => {
                        const editedValue = feeInputs[course.id] ?? String(course.currentFee);
                        const isSaving = savingCourseId === course.id;
                        const unchanged = Number(editedValue) === course.currentFee;
                        return (
                          <tr key={course.id}>
                            <td className="px-4 py-2.5 font-medium text-slate-900">
                              {course.name}
                            </td>
                            <td className="px-4 py-2.5 text-right font-mono font-semibold text-slate-900">
                              {formatTaka(course.currentFee)}
                            </td>
                            <td className="px-4 py-2.5 text-xs text-slate-600">
                              {formatDhakaDateTime(course.updatedAt)}
                            </td>
                            <td className="px-4 py-2 text-right">
                              <div className="inline-flex items-center gap-2">
                                <input
                                  type="number"
                                  min={1}
                                  step={1}
                                  value={editedValue}
                                  onChange={(e) =>
                                    setFeeInputs((prev) => ({
                                      ...prev,
                                      [course.id]: e.target.value,
                                    }))
                                  }
                                  className="w-28 border border-slate-300 rounded px-2.5 py-1 text-sm font-mono text-right focus:outline-none focus:ring-2 focus:ring-slate-900"
                                />
                                <button
                                  type="button"
                                  disabled={isSaving || unchanged}
                                  onClick={() => handleUpdateCourseFee(course)}
                                  className="px-3 py-1 bg-slate-900 text-white text-xs font-semibold rounded hover:bg-slate-800 disabled:opacity-40"
                                >
                                  {isSaving ? 'Saving...' : 'Update Fee'}
                                </button>
                              </div>
                            </td>
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
              </div>
            ))}
          </div>
        )}
      </section>
    </div>
  );
}
