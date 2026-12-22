import { describe, expect, it } from "vitest";
import { countdown, list } from "./format";

describe("countdown", () => {
  // A wait under an hour is written as minutes and seconds in the chosen
  // language, with the seconds shown even when zero. Risk: a lockout
  // countdown that reads wrongly or hides how long is left.
  it("shows minutes and seconds under an hour", () => {
    expect(countdown(15 * 60 * 1000, "it")).toBe("15 min 0 s");
    expect(countdown(62_000, "en")).toBe("1 min 2 sec");
  });

  // Hours appear in a wait only once it lasts an hour or more, and then
  // minutes and seconds follow. Risk: a countdown cluttered with a
  // meaningless "0 h", or one that drops hours and understates the wait.
  it("adds hours only once there is an hour to show", () => {
    expect(countdown((3600 + 65) * 1000, "it")).toBe("1 h 1 min 5 s");
  });

  // A wait under a minute shows only seconds, a fraction of a second rounds
  // up so the countdown never shows zero while time remains, and a wait
  // already over shows zero rather than a negative. Risk: a lockout that
  // appears to end early or counts below zero.
  it("shows seconds alone at the end, and never below zero", () => {
    expect(countdown(4_200, "it")).toBe("5 s");
    expect(countdown(-1_000, "it")).toBe("0 s");
  });

  // Units are written with the chosen language's own words, never English
  // abbreviations. Risk: an operator reading a countdown in a language they
  // do not speak.
  it("uses the language's own units", () => {
    expect(countdown(62_000, "ja")).toBe("1 分 2 秒");
  });
});

describe("list", () => {
  // Rule: names are joined with the chosen language's own words and
  // punctuation, one name alone as it is. Tried in English and Italian with
  // three names, and with one.
  // Risk: a list of parameters that reads as English in every language.
  it("joins names the way the language does", () => {
    expect(list(["Id", "Code", "Key"], "en")).toBe("Id, Code, and Key");
    expect(list(["Id", "Code", "Key"], "it")).toBe("Id, Code e Key");
    expect(list(["Id"], "it")).toBe("Id");
  });
});
