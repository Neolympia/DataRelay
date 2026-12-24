import { Component, type ErrorInfo, type ReactNode } from "react";
import { useI18n } from "./i18n";
import { Path, ScreenState, ScreenTitle, screenAction, StandaloneFrame, stepText } from "./StandaloneFrame";
import { Button } from "./Button";

type State = { fault: Error | null };

// An error the page did not foresee, thrown while it draws, would otherwise
// leave it blank, with nothing to say whether DataRelay itself still runs:
// the page says it stopped, that nothing behind it did, and offers to load
// it again. The error's own words stay on screen, for whoever reports it.
export class PageFault extends Component<{ children: ReactNode }, State> {
  state: State = { fault: null };

  static getDerivedStateFromError(error: unknown): State {
    return { fault: error instanceof Error ? error : new Error(String(error)) };
  }

  componentDidCatch(error: unknown, info: ErrorInfo) {
    console.error(error, info.componentStack);
  }

  render() {
    return this.state.fault === null ? this.props.children : <PageFaultScreen fault={this.state.fault} />;
  }
}

function PageFaultScreen({ fault }: { fault: Error }) {
  const { t } = useI18n();
  return (
    <StandaloneFrame>
      <div className="space-y-4">
        <ScreenTitle>{t("pageFault.title")}</ScreenTitle>
        <ScreenState shape="diamond" tone="text-hot">
          {t("pageFault.state")}
        </ScreenState>
        <p className={stepText}>{t("pageFault.text")}</p>
      </div>
      <div className="space-y-1">
        <p className="text-small text-text-muted">{t("pageFault.message")}</p>
        <Path>{fault.message}</Path>
      </div>
      <Button type="button" look="primary" sign="again" className={screenAction} onClick={() => location.reload()}>
        {t("pageFault.reload")}
      </Button>
    </StandaloneFrame>
  );
}
