import { defineConfig } from 'eslint/config';
import eslintConfigPrettier from 'eslint-config-prettier';
import tseslint from 'typescript-eslint';

// Type-aware linting with typescript-eslint's strict and stylistic presets (tsconfig.json). Violations that existed
// when this was switched on are recorded in eslint-suppressions.json: they don't fail `npm run lint`, but any new one
// does. Rewritten code sheds its entries; drop them with `npx eslint . --prune-suppressions`. Never add entries by hand.
export default defineConfig(
  { ignores: ['test-results/', 'playwright-report/'] },
  {
    files: ['**/*.ts'],
    extends: [tseslint.configs.strictTypeChecked, tseslint.configs.stylisticTypeChecked],
    languageOptions: { parserOptions: { projectService: true, tsconfigRootDir: import.meta.dirname } },
  },
  eslintConfigPrettier,
);
