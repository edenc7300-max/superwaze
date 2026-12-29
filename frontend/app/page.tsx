// Root route. Restores the home page after a half-finished refactor left no
// app/page.tsx (which made "/" return 404). The shopping-list workspace is the
// home the bottom-nav links to ("/"), so serve it here.
export { default } from './shopping-list-page';
