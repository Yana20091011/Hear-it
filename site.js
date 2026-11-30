const audio = new Audio();
const status = document.getElementById('demo-status');
const stop = document.getElementById('stop-demo');
const lineList = document.querySelector('.demo-lines');
const lines = Array.from(lineList.querySelectorAll('.demo-line'));
let activeLine = null;
let playback = 0;

function finish(message) {
  stop.disabled = true;
  status.textContent = message;
}

for (const button of lines) {
  button.addEventListener('click', async () => {
    const request = ++playback;
    audio.pause();
    activeLine?.removeAttribute('aria-current');
    activeLine = button;
    button.setAttribute('aria-current', 'true');
    audio.src = 'assets/' + button.dataset.clip;
    audio.playbackRate = 0.95;
    stop.disabled = false;
    status.textContent = 'Reading this line';
    try {
      await audio.play();
    } catch {
      if (request === playback) finish('Audio could not start');
    }
  });
}

lineList.addEventListener('keydown', event => {
  if (!['ArrowUp', 'ArrowDown'].includes(event.key) || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
  const current = lines.indexOf(event.target);
  if (current < 0) return;
  event.preventDefault();
  const next = lines[current + (event.key === 'ArrowDown' ? 1 : -1)];
  if (!next) return;
  next.focus();
  next.click();
});

audio.addEventListener('ended', () => finish('Ready to read'));
stop.addEventListener('click', () => {
  playback += 1;
  audio.pause();
  finish('Audio stopped');
});

const addresses = {chrome: 'chrome://extensions', edge: 'edge://extensions'};
const address = document.getElementById('extension-address');
const copyStatus = document.getElementById('copy-status');
const browserChoices = document.querySelectorAll('.browser-choice');
for (const choice of browserChoices) {
  choice.addEventListener('click', () => {
    for (const button of browserChoices) button.setAttribute('aria-pressed', String(button === choice));
    address.textContent = addresses[choice.dataset.browser];
    copyStatus.textContent = '';
  });
}

document.getElementById('copy-address').addEventListener('click', async () => {
  try {
    await navigator.clipboard.writeText(address.textContent);
    copyStatus.textContent = 'Address copied.';
  } catch {
    copyStatus.textContent = 'Select and copy the address shown above.';
  }
});
