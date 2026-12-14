import { useEffect, useState, type FormEvent } from 'react';
import { Navigate, useNavigate } from 'react-router-dom';
import { errorMessage } from '../api/client';
import { getDocuments, getProfile, uploadDocument } from '../api/endpoints';
import type { KycDocumentKind, KycDocumentView, LegalType } from '../api/types';
import { useLoad } from '../api/useLoad';
import { useAuth } from '../auth/AuthContext';
import { Section } from '../components/Section';

// Onboarding step between registration (SCR-01A/B/C) and 2FA (SCR-02): the document uploads of the SCR-01 screens
// ("Upload ID / Passport", "Passport Scan", "Erasmus Proof", "Certificate"). It comes after registering because an
// upload needs the signed-in user. The API checks the real type from the file's content and stores it encrypted
// (ADR-S007); here we only catch the obvious mistakes (wrong type, too big) before uploading.

const maxBytes = 5 * 1024 * 1024;
const allowedExtensions = ['pdf', 'jpg', 'jpeg', 'png'];

interface Slot {
  kind: KycDocumentKind;
  label: string;
  required: boolean;
  hint?: string;
}

// What each track uploads, as on the SCR-01A/B/C mock-ups.
const slots: Record<LegalType, Slot[]> = {
  Local: [{ kind: 'IdentityDocument', label: 'ID card or passport', required: true }],
  Foreign: [
    { kind: 'IdentityDocument', label: 'Passport scan', required: true },
    { kind: 'StudentCertificate', label: 'Erasmus proof', required: false, hint: 'Erasmus students: learning agreement or university certificate.' },
  ],
  Business: [{ kind: 'RegistryExtract', label: 'Certificate: registry extract', required: true }],
};

/** The required documents this user hasn't uploaded yet. */
function missingRequired(legalType: LegalType, uploaded: KycDocumentView[]) {
  return slots[legalType].filter((s) => s.required && !latest(uploaded, s.kind));
}

/**
 * Where the 2FA setup page should send this user: back to the documents, on to the bank when 2FA is already on, or
 * stay for the setup. When the check itself fails it says '2fa' and the page carries on with its own error handling.
 */
export async function nextOnboardingStep(): Promise<'documents' | '2fa' | 'done'> {
  try {
    // Both at once: one round trip instead of two before the 2FA page appears.
    const [profile, documents] = await Promise.all([getProfile(), getDocuments()]);
    if (profile.twoFactorEnabled) {
      return 'done';
    }
    if (profile.kycStatus === 'Pending' && missingRequired(profile.legalType, documents).length > 0) {
      return 'documents';
    }
  } catch {
    // Fall through to the setup.
  }
  return '2fa';
}

export function OnboardingDocumentsPage() {
  const profile = useLoad(getProfile);
  const documents = useLoad(getDocuments);
  const navigate = useNavigate();
  const { session, markVerified } = useAuth();

  // Onboarding is done (maybe in another tab): nothing to upload here any more. The session learns it first, so the
  // onboarding guard doesn't send the user straight back.
  // Only Verified: a Rejected user hasn't finished onboarding and must not be let into the bank (ADR-S004).
  const verified = profile.data?.kycStatus === 'Verified';
  useEffect(() => {
    if (verified) {
      markVerified();
    }
  }, [verified, markVerified]);
  if (verified) {
    return session?.kycStatus === 'Pending' ? <p className="muted">Loading…</p> : <Navigate to="/" replace />;
  }

  return (
    <div className="setup">
      <p className="muted">Step 2 of 3</p>
      <h1>Upload your documents</h1>
      <section className="card" aria-labelledby="documents-title">
        <h2 id="documents-title">Identity documents</h2>
        <p className="muted">PDF, JPG or PNG, up to 5 MB each. Your files are stored encrypted.</p>
        <Section
          error={profile.error ?? documents.error}
          loaded={profile.data && documents.data ? { legalType: profile.data.legalType, uploaded: documents.data } : undefined}
        >
          {({ legalType, uploaded }) => {
            const missing = missingRequired(legalType, uploaded);
            return (
              <>
                {slots[legalType].map((slot) => (
                  <UploadRow key={slot.kind} slot={slot} uploaded={latest(uploaded, slot.kind)} onUploaded={documents.reload} />
                ))}
                {missing.length > 0 && <p className="muted">Upload the required documents to continue.</p>}
                <button type="button" disabled={missing.length > 0} onClick={() => navigate('/setup-2fa')}>
                  Next: Set up 2FA
                </button>
              </>
            );
          }}
        </Section>
      </section>
    </div>
  );
}

/** The newest upload of this kind (the API lists newest first). */
function latest(documents: KycDocumentView[], kind: KycDocumentKind) {
  return documents.find((d) => d.kind === kind);
}

/** A problem we can see without asking the API, or null when the file looks fine. */
function checkFile(file: File | null): string | null {
  if (!file) {
    return 'Choose a file.';
  }
  const extension = file.name.split('.').pop()?.toLowerCase() ?? '';
  if (!allowedExtensions.includes(extension)) {
    return 'Only PDF, JPG and PNG files are accepted.';
  }
  if (file.size === 0 || file.size > maxBytes) {
    return 'Upload a file of at most 5 MB.';
  }
  return null;
}

function UploadRow({ slot, uploaded, onUploaded }: { slot: Slot; uploaded?: KycDocumentView; onUploaded: () => void }) {
  const [file, setFile] = useState<File | null>(null);
  // A new key clears the file input after an upload (its value can't be set from React).
  const [inputKey, setInputKey] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    const problem = checkFile(file);
    setError(problem);
    if (problem || !file) {
      return;
    }
    setBusy(true);
    try {
      await uploadDocument(slot.kind, file);
      setFile(null);
      setInputKey((k) => k + 1);
      onUploaded();
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="document-slot" onSubmit={submit} aria-label={slot.label}>
      <div className="document-head">
        <strong>{slot.label}</strong>
        {!slot.required && <span className="badge">optional</span>}
        <span className="spacer" />
        {uploaded ? (
          <span className="success" role="status">
            {uploaded.fileName} OK
          </span>
        ) : (
          <span className="muted">Not uploaded</span>
        )}
      </div>
      {slot.hint && <p className="muted hint">{slot.hint}</p>}
      <div className="document-pick">
        <input
          key={inputKey}
          type="file"
          aria-label={`${slot.label} file`}
          accept=".pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png"
          onChange={(e) => setFile(e.target.files?.[0] ?? null)}
        />
        <button type="submit" className="secondary" disabled={busy}>
          {busy ? 'Uploading…' : uploaded ? 'Replace' : 'Upload'}
        </button>
      </div>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
    </form>
  );
}
