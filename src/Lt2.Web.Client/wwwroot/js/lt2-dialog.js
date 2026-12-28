// The site's dialogs (design 8.16.8) are the browser's own <dialog>, opened over the page: it keeps the focus inside, makes the
// page behind unreachable and gives the focus back to the pressed button when it closes. Only opening and closing need a script.
export const open = (dialog) => {
  if (!dialog.open) dialog.showModal();
};

export const close = (dialog) => {
  if (dialog.open) dialog.close();
};
