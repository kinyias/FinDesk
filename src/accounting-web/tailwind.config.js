/** @type {import('tailwindcss').Config} */
export default {
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  corePlugins: {
    preflight: false,
  },
  theme: {
    extend: {
      colors: {
        brand: {
          DEFAULT: '#0070F4',
          hover: '#0052CC',
          soft: '#EFF6FF',
        },
        canvas: '#F4F6F8',
      },
      fontFamily: {
        sans: ['"Be Vietnam Pro"', '"Inter"', '"Segoe UI"', 'system-ui', 'sans-serif'],
      },
    },
  },
  plugins: [],
};
