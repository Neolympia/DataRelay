import { useEffect, useRef, useState } from "react";
import type { EngineSnapshot } from "./engine";
import { useI18n, type Translate } from "./i18n";
import { newsOf, nothingKnown, type News } from "./news";

// The longest a screen reader waits between two things the page says: news
// that comes closer together is said together, at most once in this time.
export const sayEvery = 5000;

// The most changes named at once; the others are counted.
const mostNamed = 3;

type Props = { snapshot: EngineSnapshot | null; online: boolean };

// Says the plant's changes to a screen reader, as a status that waits for a
// pause in what the reader is saying. Hidden from the eye, which sees the
// same changes on the tiles. The text is emptied once said, so the same news
// later is said again.
export function LiveNews({ snapshot, online }: Props) {
  const { t } = useI18n();
  const known = useRef(nothingKnown());
  const wasOnline = useRef<boolean | null>(null);
  const spokeAt = useRef(Number.NEGATIVE_INFINITY);
  const [waiting, setWaiting] = useState<News[]>([]);
  const [said, setSaid] = useState<News[]>([]);

  useEffect(() => {
    if (snapshot !== null) {
      const news = newsOf(known.current, snapshot);
      if (news.length > 0) {
        setWaiting((before) => [...before, ...news]);
      }
    }
  }, [snapshot]);

  // The first link made at opening is not news: there was none to lose.
  useEffect(() => {
    if (wasOnline.current !== null && wasOnline.current !== online) {
      setWaiting((before) => [...before, { kind: online ? "online" : "offline" }]);
    }
    if (online || wasOnline.current !== null) {
      wasOnline.current = online;
    }
  }, [online]);

  useEffect(() => {
    if (waiting.length === 0) {
      return;
    }
    const timer = window.setTimeout(
      () => {
        spokeAt.current = Date.now();
        setSaid(waiting);
        setWaiting([]);
      },
      Math.max(0, spokeAt.current + sayEvery - Date.now()),
    );
    return () => window.clearTimeout(timer);
  }, [waiting]);

  useEffect(() => {
    if (said.length === 0) {
      return;
    }
    const timer = window.setTimeout(() => setSaid([]), sayEvery / 2);
    return () => window.clearTimeout(timer);
  }, [said]);

  return (
    <p role="status" className="sr-only">
      {said.length > 0 && sentence(said, t)}
    </p>
  );
}

function sentence(news: News[], t: Translate): string {
  const named = news.slice(0, mostNamed).map((each) => newsText(each, t));
  const rest = news.length - named.length;
  return (rest > 0 ? [...named, t("live.more", { count: rest })] : named).join(" ");
}

function newsText(news: News, t: Translate): string {
  switch (news.kind) {
    case "connected":
      return t("live.connected", { station: news.station });
    case "disconnected":
      return t("live.disconnected", { station: news.station });
    case "failing":
      return t("live.failing", { station: news.station, transaction: news.transaction });
    case "recovered":
      return t("live.recovered", { station: news.station, transaction: news.transaction });
    case "offline":
      return t("live.offline");
    case "online":
      return t("live.online");
  }
}
