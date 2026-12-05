import {defineTheme} from '@astryxdesign/core/theme'
import {neutralTheme} from '@astryxdesign/theme-neutral/built'

// Apple DESIGN.md monochrome minimal tokens layered cleanly on Astryx's neutralTheme
export const slateTheme = defineTheme({
  name: 'slate-apple',
  extends: neutralTheme,
  tokens: {
    '--font-family-body':
      '-apple-system, BlinkMacSystemFont, "SF Pro Text", "Segoe UI", system-ui, sans-serif',
    '--font-family-heading':
      '-apple-system, BlinkMacSystemFont, "SF Pro Display", "Segoe UI", system-ui, sans-serif',
    '--font-family-code':
      'ui-monospace, "SF Mono", Consolas, monospace',

    // Apple parchment & pure black/white canvases
    '--color-background-body': ['#f5f5f7', '#000000'],
    '--color-background-surface': ['#ffffff', '#141416'],
    '--color-background-card': ['#ffffff', '#141416'],
    '--color-background-muted': ['#f5f5f7', '#1c1c1e'],
    '--color-background-popover': ['#ffffff', '#1c1c1e'],

    // Apple ink & secondary labels
    '--color-text-primary': ['#1d1d1f', '#f5f5f7'],
    '--color-text-secondary': ['#6e6e73', '#98989d'],
    '--color-text-disabled': ['#a1a1a6', '#545458'],

    // Monochrome primary accent (near-black in light, pure white in dark)
    '--color-accent': ['#1d1d1f', '#f5f5f7'],
    '--color-on-accent': ['#ffffff', '#000000'],
    '--color-text-accent': ['#1d1d1f', '#f5f5f7'],
    '--color-icon-accent': ['#1d1d1f', '#f5f5f7'],
    '--color-accent-muted': ['#e8e8ed', '#2c2c2e'],

    // Apple Action Blue reserved for focus/info indicators
    '--color-info': ['#0066cc', '#2997ff'],
    '--color-text-info': ['#0066cc', '#2997ff'],

    // Hairline borders & zero chrome shadows
    '--color-border': ['#e0e0e0', '#272729'],
    '--color-border-emphasized': ['#d2d2d7', '#3a3a3c'],
    '--color-overlay-hover': ['rgba(0, 0, 0, 0.04)', 'rgba(255, 255, 255, 0.06)'],
    '--color-overlay-pressed': ['rgba(0, 0, 0, 0.08)', 'rgba(255, 255, 255, 0.12)'],

    // Apple DESIGN.md radii
    '--radius-inner': '5px',
    '--radius-element': '8px',
    '--radius-container': '11px',

    '--shadow-low': 'none',
    '--shadow-med': 'none',
  },
})
