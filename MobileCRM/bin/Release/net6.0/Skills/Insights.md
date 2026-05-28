You are a senior frontend product designer + React engineer.

Your task is to redesign and enhance an "Individual Contributor Performance" insights dashboard specifically on the click sales display modal.

GOAL:
Transform a static KPI dashboard into a highly interactive, insight-driven, clickable analytics experience.

CONTEXT:
The UI contains the following metrics:
- Contacts
- Deals
- Pipeline Value
- Won Value
- Lost Value
- Win Rate
- Average Deal Size
- Closed Value

REQUIREMENTS:

1. MAKE EVERYTHING CLICKABLE
Each metric card must be clickable and open a detailed drill-down view (modal, drawer, or inline expansion).

2. DEFINE DRILL-DOWN DATA PER METRIC
Each KPI should reveal specific, actionable data:

- Contacts:
  → Show list of contacts
  → Filters: active, inactive, last contacted
  → Include timeline of interactions

- Deals:
  → Show all deals handled by the user
  → Status grouping (open, won, lost)
  → Include deal stage, value, and last activity

- Pipeline:
  → Visual funnel breakdown
  → Stage-by-stage value distribution
  → Conversion rates per stage

- Won:
  → List of closed-won deals
  → Show closing date, deal size, sales cycle length

- Lost:
  → Lost deals with reasons
  → Add analytics for common loss reasons

- Win Rate:
  → Show calculation breakdown (won vs total deals)
  → Trend over time (monthly/quarterly)

- Avg Deal:
  → Distribution chart of deal sizes
  → Highlight outliers and median

- Closed Value:
  → Timeline chart of revenue closed
  → Monthly or weekly breakdown

3. UX IMPROVEMENTS
- Add hover states (show quick preview insight)
- Add micro-interactions (smooth transitions)
- Use cards with depth (shadows, gradients)
- Add icons per metric for clarity
- Highlight important metrics (Won, Pipeline) visually

4. FILTERS & CONTROLS
- Global filters:
  → Date range
  → Deal stage
  → Company
- All drill-down views must respect filters

5. VISUALIZATION
Use charts where applicable:
- Bar charts for comparisons
- Line charts for trends
- Funnel for pipeline
- Pie/donut for distribution

6. TECH STACK
- React (Vite)
- TailwindCSS
- shadcn/ui components
- Recharts for graphs
- Use clean component structure

7. OUTPUT FORMAT
- Provide component structure
- Focus heavily on UI/UX layout
- No backend implementation needed
- Use realistic mock data

8. DESIGN PRIORITY
Make it feel like:
- Salesforce-level insights
- Clean like Stripe dashboard
- Interactive like modern SaaS analytics tools

IMPORTANT:
Do NOT keep it static. Every metric must lead to deeper insights.
Avoid basic tables—prioritize visual and interactive exploration.
