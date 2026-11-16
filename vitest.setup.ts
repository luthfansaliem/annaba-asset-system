import "@testing-library/jest-dom/vitest";
import { setLang } from "@/i18n";
setLang("en", false); // component tests read English text; the app itself defaults to Indonesian
