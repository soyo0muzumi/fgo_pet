import { useCallback, useEffect, useRef, useState } from "react";
import { stepFocusMinutes } from "./focusIvClock";

export interface FocusPresetControls {
  minutes: number | null;
  set: (minutes: number) => void;
  step: (currentMinutes: number, delta: number, debounce: boolean) => void;
}

const scrollDebounceMs = 150;

export function useFocusPreset(save: (minutes: number) => Promise<boolean>) {
  const [minutes, setMinutes] = useState<number | null>(null);
  const latest = useRef<number | null>(null);
  const pending = useRef<number | null>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const inFlight = useRef<Promise<boolean> | null>(null);

  const flush = useCallback((): Promise<boolean> => {
    clearTimeout(timer.current);
    timer.current = undefined;
    if (pending.current === null) return inFlight.current ?? Promise.resolve(true);

    const value = pending.current;
    pending.current = null;
    const write = (inFlight.current ?? Promise.resolve(true)).then(() => save(value));
    inFlight.current = write;
    const settle = () => {
      if (inFlight.current !== write) return;
      inFlight.current = null;
      if (pending.current === null) {
        latest.current = null;
        setMinutes(null);
      }
    };
    void write.then(settle, settle);
    return write;
  }, [save]);

  useEffect(() => () => clearTimeout(timer.current), []);

  const queue = (value: number, debounce: boolean) => {
    if (latest.current === value) return;
    latest.current = value;
    pending.current = value;
    setMinutes(value);
    clearTimeout(timer.current);
    if (debounce) timer.current = setTimeout(() => { void flush(); }, scrollDebounceMs);
    else void flush();
  };

  return {
    controls: {
      minutes,
      set: (value: number) => queue(value, false),
      step: (current: number, delta: number, debounce: boolean) => {
        const base = latest.current ?? current;
        const next = stepFocusMinutes(base, delta);
        if (next !== base) queue(next, debounce);
      },
    } satisfies FocusPresetControls,
    flush,
  };
}
