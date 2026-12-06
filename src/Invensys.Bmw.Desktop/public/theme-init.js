(() => {
  const theme = localStorage.getItem('viewModeColorScheme') === 'dark' ? 'dark' : 'light';
  document.body.classList.remove('light', 'dark');
  document.body.classList.add(theme);
  const scale = Number(localStorage.getItem('bmwUiScale') ?? 100);
  if (Number.isInteger(scale) && scale >= 80 && scale <= 160)
    document.documentElement.style.setProperty('--i-ui-scale', String(scale / 100));
})();
