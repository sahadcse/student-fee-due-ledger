interface AlertBannerProps {
  type: 'error' | 'success' | 'info';
  title?: string;
  message: string;
  onDismiss?: () => void;
}

export function AlertBanner({ type, title, message, onDismiss }: AlertBannerProps) {
  const styles =
    type === 'error'
      ? 'bg-red-50 border-red-300 text-red-900'
      : type === 'success'
      ? 'bg-emerald-50 border-emerald-300 text-emerald-900'
      : 'bg-amber-50 border-amber-300 text-amber-900';

  return (
    <div
      role="alert"
      className={`border rounded-md px-4 py-3 flex items-start justify-between gap-3 ${styles}`}
    >
      <div className="text-sm">
        {title && <p className="font-semibold mb-0.5">{title}</p>}
        <p className="leading-relaxed break-words">{message}</p>
      </div>
      {onDismiss && (
        <button
          type="button"
          onClick={onDismiss}
          aria-label="Dismiss alert"
          className="text-xs font-semibold px-2 py-1 rounded hover:bg-black/5 shrink-0"
        >
          বন্ধ করুন ✕
        </button>
      )}
    </div>
  );
}
