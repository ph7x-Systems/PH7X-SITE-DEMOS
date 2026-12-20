const spfxProfile = require('@microsoft/eslint-config-spfx/lib/flat-profiles/react');

module.exports = [
  // The tests are compiled for Node.js by tsconfig.test.json and never enter the SPFx program, so the
  // type-aware SPFx rules, which read tsconfig.json, cannot run on them.
  { ignores: ['tests/**'] },
  ...spfxProfile,
  {
    files: ['**/*.ts', '**/*.tsx'],
    languageOptions: {
      parserOptions: {
        tsconfigRootDir: __dirname,
        project: './tsconfig.json'
      }
    }
  }
];
