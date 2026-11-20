import React from "react";
import { motion } from "motion/react";

interface IdlePeekCornerProps {
  side: "left" | "right";
  activeIndexLabel: string;
  screenWatchActive: boolean;
  unreadCount: number;
  onOpen: () => void;
}

export const IdlePeekCorner: React.FC<IdlePeekCornerProps> = ({
  side,
  activeIndexLabel,
  screenWatchActive,
  unreadCount,
  onOpen,
}) => {
  return (
    <motion.button
      type="button"
      data-hit-region="true"
      onClick={onOpen}
      title="展开随身卡堆"
      aria-label="展开随身卡堆"
      initial={{ opacity: 0, scale: 0.85 }}
      animate={{ opacity: 1, scale: 1 }}
      exit={{ opacity: 0, scale: 0.85 }}
      whileHover={{ y: -3, scale: 1.04 }}
      whileTap={{ scale: 0.94 }}
      transition={{ type: "spring", stiffness: 360, damping: 26 }}
      className={`idle-peek-wrap hit-active side-${side}`}
    >
      <div
        style={{
          position: "relative",
          width: "100%",
          height: "100%",
        }}
      >
        <div
          style={{
            position: "absolute",
            inset: 0,
            borderRadius: "10px",
            border: "1px solid var(--line)",
            background: "color-mix(in srgb, var(--paper-sunk) 86%, transparent)",
            transform: side === "left" ? "rotate(-11deg) translateX(-4px)" : "rotate(11deg) translateX(4px)",
          }}
        />
        <div
          style={{
            position: "absolute",
            inset: 0,
            borderRadius: "10px",
            border: "1px solid color-mix(in srgb, var(--primary) 45%, var(--line))",
            background: "color-mix(in srgb, var(--surface) 88%, transparent)",
            backdropFilter: "blur(10px)",
            boxShadow: "0 8px 20px color-mix(in srgb, #000000 18%, transparent)",
            display: "flex",
            flexDirection: "column",
            alignItems: "center",
            justifyContent: "center",
            gap: "6px",
          }}
        >
          <span
            style={{
              fontSize: "13px",
              fontWeight: 600,
              color: "var(--primary)",
              lineHeight: 1,
            }}
          >
            {activeIndexLabel}
          </span>
          <div style={{ display: "flex", alignItems: "center", gap: "5px" }}>
            <span
              style={{
                width: "6px",
                height: "6px",
                borderRadius: "999px",
                background: screenWatchActive ? "var(--ok)" : "var(--muted)",
              }}
            />
            {unreadCount > 0 && (
              <span
                className="led-pulse"
                style={{
                  width: "6px",
                  height: "6px",
                  borderRadius: "999px",
                  background: "var(--warning-tone)",
                }}
              />
            )}
          </div>
        </div>
      </div>
    </motion.button>
  );
};
