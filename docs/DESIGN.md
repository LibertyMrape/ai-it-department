# Vaultline design colours

Vaultline is sold to offices, clinics and firms. Buyers in the corporate world trust software that looks calm, steady and familiar, the way their bank and their email do. So the colour scheme follows the pattern most business software uses:

- **Navy** for the brand and main buttons. Banks, insurers and enterprise IT tools use it because it reads as reliable.
- **Cool greys** for backgrounds, borders and secondary text, so data stays the focus.
- **One teal accent** for the action we want people to take next (a suggested fix, an approval). Using only one accent keeps the screen quiet.
- **Green, amber and red only for status** (healthy, needs attention, problem). They never decorate, so a red badge always means something.

## The palette

| Token | Hex | Used for |
|---|---|---|
| `primary` | `#1e3a5f` | Brand, main buttons, links |
| `sidebar` | `#0f2137` | Sidebar and sign-in panel |
| `sidebar-foreground` | `#d6e0eb` | Text on the sidebar |
| `accent` | `#0f766e` | Suggested actions, approvals, the logo tile |
| `highlight` | `#5fd3c3` | Accent icons on the dark sidebar only |
| `background` | `#f4f6f9` | Page background |
| `card` | `#ffffff` | Cards, tables, dialogs |
| `foreground` | `#172033` | Main text |
| `muted-foreground` | `#526073` | Secondary text |
| `border` / `input` | `#d9e0e8` / `#c9d2dd` | Lines and form fields |
| `ring` | `#2563eb` | Keyboard focus outline |
| `success` | `#166534` | Healthy, done |
| `warning` | `#92400e` | Needs attention |
| `destructive` | `#b42318` | Failed, risky, delete |

The tokens live in `web/src/index.css`. The public chat page (`src/AiItDepartment.Api/wwwroot`) is the dark version of the same scheme: slate background, blue-600 buttons, teal for the network check.

## Contrast

Every text colour meets WCAG 2.1 AA (4.5:1 or better) on the surface it sits on. The tightest pairs:

| Pair | Ratio |
|---|---|
| Muted text on muted panel | 5.49 |
| White on teal accent | 5.47 |
| Accent badge text on its tint | 4.64 |
| Warning badge text on its tint | 5.59 |
| Success badge text on its tint | 5.95 |
| Focus ring on page | 4.77 (3:1 needed) |

## Rules for anyone changing the UI, people or AI agents

1. Use the tokens (`bg-primary`, `text-muted-foreground`, `bg-accent`). Never hard-code a hex colour or a Tailwind palette class such as `bg-indigo-500` in the portal.
2. One accent per screen. If two things compete for attention, make one of them a normal button.
3. Green, amber and red are for status only. Don't use them for branding or decoration.
4. Check contrast before adding a new colour pair. Body text needs 4.5:1, large text and focus outlines need 3:1.
5. Never show meaning by colour alone. Pair status colours with a word or icon ("Failed", a warning sign) for colour-blind users.
6. Keep the look plain: white cards, thin borders, small radius, no gradients except the logo.
