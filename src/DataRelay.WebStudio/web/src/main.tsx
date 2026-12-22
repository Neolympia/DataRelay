import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import App from "./App";
import { I18nProvider, startingCatalogue } from "./i18n";
import { PageFault } from "./PageFault";
import "./index.css";

void startingCatalogue().then((catalogue) =>
  createRoot(document.getElementById("root")!).render(
    <StrictMode>
      <I18nProvider initial={catalogue}>
        <PageFault>
          <App />
        </PageFault>
      </I18nProvider>
    </StrictMode>,
  ),
);
