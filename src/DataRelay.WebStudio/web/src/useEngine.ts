import { HubConnectionBuilder, HubConnectionState } from "@microsoft/signalr";
import { useEffect, useState } from "react";
import { studioFetch, studioHeader } from "./access";
import type { EngineSnapshot } from "./engine";

// Holds the live picture of the engine. The first paint comes from the REST
// endpoint so the page is never blank while the socket is negotiating, then
// the hub takes over and pushes every change. Whenever the server stops
// answering, lost is called so the page can check whether the session has
// simply expired.
export function useEngine(lost: () => void) {
  const [snapshot, setSnapshot] = useState<EngineSnapshot | null>(null);
  const [online, setOnline] = useState(false);

  useEffect(() => {
    let cancelled = false;

    studioFetch("/api/state")
      .then((response) => {
        if (response.status === 401) {
          lost();
        }
        return response.json();
      })
      .then((state: EngineSnapshot) => {
        if (!cancelled) {
          setSnapshot((current) => (current === null ? state : current));
        }
      })
      .catch(() => undefined);

    // The header lets the negotiation through, which the channel opens by.
    const connection = new HubConnectionBuilder().withUrl("/hub/live", { headers: studioHeader }).withAutomaticReconnect().build();

    connection.on("state", (state: EngineSnapshot) => setSnapshot(state));
    connection.onreconnected(() => setOnline(true));
    connection.onreconnecting(() => setOnline(false));
    connection.onclose(() => {
      setOnline(false);
      lost();
    });
    connection
      .start()
      .then(() => setOnline(true))
      .catch(() => {
        setOnline(false);
        lost();
      });

    return () => {
      cancelled = true;
      if (connection.state !== HubConnectionState.Disconnected) {
        void connection.stop();
      }
    };
  }, [lost]);

  return { snapshot, online };
}

// Re-renders once a second so the "connected for 4 min" labels keep moving
// without the server having to resend anything.
export function useClock() {
  const [, setTick] = useState(0);

  useEffect(() => {
    const timer = window.setInterval(() => setTick((value) => value + 1), 1000);
    return () => window.clearInterval(timer);
  }, []);
}
