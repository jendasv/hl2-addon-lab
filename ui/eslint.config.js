import pluginVue from 'eslint-plugin-vue'
import tseslint from 'typescript-eslint'
import vueI18n from '@intlify/eslint-plugin-vue-i18n'

export default tseslint.config(
  { ignores: ['dist/**', 'node_modules/**'] },
  ...tseslint.configs.recommended,
  ...pluginVue.configs['flat/recommended'],
  {
    files: ['**/*.vue'],
    languageOptions: { parserOptions: { parser: tseslint.parser } },
  },
  ...vueI18n.configs.recommended,
  {
    settings: {
      'vue-i18n': { localeDir: './src/locales/*.json', messageSyntaxVersion: '^11.0.0' },
    },
    rules: {
      // ADR-14: no hard-coded UI text in components.
      '@intlify/vue-i18n/no-raw-text': 'error',
      '@intlify/vue-i18n/no-missing-keys': 'error',
      // keys built at runtime: t(`detail.image.${k}`), t(`install.status.${s}`), t(`rpc.error.${code}`), t(`state.${kind}`)
      '@intlify/vue-i18n/no-unused-keys': [
        'error',
        { extensions: ['.ts', '.vue'], ignores: ['/^detail\.image\./', '/^detail\.kind\./', '/^detail\.istate\./', '/^install\.status\./', '/^rpc\.error\./', '/^state\./', '/^paste\.error\./', '/^status\.watchBlock\./', '/^deploy\.status\./', '/^compare\.version$/', '/^addons\.source\./', '/^refine\.outcome\./', '/^settings\.path\./', '/^settings\.modelState\./', '/^console\.state\./', '/^game\.name\./', '/^step\./', '/^dm\.reason\./', '/^dm\.state\./'] },
      ],
      'vue/multi-word-component-names': 'off',
    },
  },
)
