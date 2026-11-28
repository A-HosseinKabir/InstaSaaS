// Voice recorder that produces a WAV file (16 kHz mono 16-bit). WAV is on Instagram's accepted list for audio,
// while browsers' MediaRecorder usually gives webm/opus, which Instagram does not accept.
export interface Recording { stop: () => Promise<Blob>; cancel: () => void }

export const MAX_RECORD_SECONDS = 300;
const TARGET_RATE = 16000;

function encodeWav(samples: Int16Array, rate: number): Blob {
  const buf = new ArrayBuffer(44 + samples.length * 2);
  const v = new DataView(buf);
  const w = (o: number, s: string) => { for (let i = 0; i < s.length; i++) v.setUint8(o + i, s.charCodeAt(i)); };
  w(0, 'RIFF'); v.setUint32(4, 36 + samples.length * 2, true); w(8, 'WAVE'); w(12, 'fmt ');
  v.setUint32(16, 16, true); v.setUint16(20, 1, true); v.setUint16(22, 1, true);
  v.setUint32(24, rate, true); v.setUint32(28, rate * 2, true); v.setUint16(32, 2, true); v.setUint16(34, 16, true);
  w(36, 'data'); v.setUint32(40, samples.length * 2, true);
  new Int16Array(buf, 44).set(samples);
  return new Blob([buf], { type: 'audio/wav' });
}

export async function startRecording(): Promise<Recording> {
  if (!navigator.mediaDevices?.getUserMedia) throw new Error('این مرورگر ضبط صدا را پشتیبانی نمی‌کند.');
  let stream: MediaStream;
  try { stream = await navigator.mediaDevices.getUserMedia({ audio: { channelCount: 1, echoCancellation: true, noiseSuppression: true } }); }
  catch { throw new Error('اجازهٔ میکروفون داده نشد. از تنظیمات مرورگر اجازه بده و دوباره امتحان کن.'); }

  const Ctx = (window.AudioContext ?? (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext);
  const ctx = new Ctx();
  const src = ctx.createMediaStreamSource(stream);
  const proc = ctx.createScriptProcessor(4096, 1, 1);
  const chunks: Float32Array[] = [];
  let total = 0;
  proc.onaudioprocess = (e) => { chunks.push(new Float32Array(e.inputBuffer.getChannelData(0))); total += e.inputBuffer.length; };
  src.connect(proc);
  proc.connect(ctx.destination);       // required by some browsers for onaudioprocess to fire; output is silent (we write nothing)

  const release = () => {
    try { proc.disconnect(); src.disconnect(); } catch { /* already */ }
    stream.getTracks().forEach((t) => t.stop());
    void ctx.close().catch(() => undefined);
  };

  return {
    cancel: release,
    stop: async () => {
      const rate = ctx.sampleRate;
      release();
      const all = new Float32Array(total);
      let o = 0;
      for (const c of chunks) { all.set(c, o); o += c.length; }
      const ratio = rate / TARGET_RATE;
      const n = Math.floor(all.length / ratio);
      const out = new Int16Array(n);
      for (let i = 0; i < n; i++) {
        // average the source samples of each target sample (simple low-pass) to avoid harsh aliasing
        const a = Math.floor(i * ratio), b = Math.min(all.length, Math.floor((i + 1) * ratio));
        let sum = 0; for (let k = a; k < b; k++) sum += all[k];
        const x = Math.max(-1, Math.min(1, b > a ? sum / (b - a) : 0));
        out[i] = x < 0 ? x * 0x8000 : x * 0x7fff;
      }
      return encodeWav(out, TARGET_RATE);
    },
  };
}
