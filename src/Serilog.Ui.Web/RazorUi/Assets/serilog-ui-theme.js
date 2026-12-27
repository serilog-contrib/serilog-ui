// Sets the chosen theme before the page is painted. It holds up the parser, so it does nothing else.
try {
  const theme = localStorage.getItem('serilog_ui_theme')
  if (theme === 'light' || theme === 'dark') document.documentElement.dataset.theme = theme
} catch {
  // the browser allows no storage
}
