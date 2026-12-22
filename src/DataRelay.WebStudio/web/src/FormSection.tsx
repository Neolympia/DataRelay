import { useId, type FormEvent, type ReactNode } from "react";

type Props = {
  title: string;
  intro?: ReactNode;
  // Given, the section is the form itself, named by its title like the section.
  onSubmit?: (event: FormEvent<HTMLFormElement>) => void;
  // For what reads better across the page, such as lines of a log; fields keep a column.
  wide?: boolean;
  // Off right under the page's title, whose rule already stands above it.
  ruled?: boolean;
  children: ReactNode;
};

// A part of a page that is not a list: a rule across the content, the title in Section
// title type, a sentence or two, then the fields in one column with the actions under
// the last, where the eye arrives. No plate holds it together: the rule, the large title
// and the space, twice as much between sections as inside one.
export function FormSection({ title, intro, onSubmit, wide = false, ruled = true, children }: Props) {
  const id = useId();
  const body = (
    <>
      <h3 id={id} className="font-display text-section-title font-bold uppercase text-text">
        {title}
      </h3>
      {intro !== undefined && <p className="max-w-[65ch] text-small text-text-muted">{intro}</p>}
      <div className={`space-y-6 max-sm:[&>button]:w-full ${wide ? "" : "max-w-xl"}`}>{children}</div>
    </>
  );
  const look = `space-y-4 ${ruled ? "border-t border-line pt-6" : ""}`;

  return onSubmit ? (
    <form onSubmit={onSubmit} aria-labelledby={id} className={look}>
      {body}
    </form>
  ) : (
    <section aria-labelledby={id} className={look}>
      {body}
    </section>
  );
}
