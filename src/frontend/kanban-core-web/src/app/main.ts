import "../styles/global.css";

const app = document.querySelector<HTMLDivElement>("#app");

if (app) {
  app.innerHTML = `
    <main class="app-shell">
      <section class="workspace">
        <p class="eyebrow">Kanban Core</p>
        <h1>Frontend workspace ready.</h1>
        <p>Build the web app from this Vite workspace and call the API through the local dev proxy.</p>
      </section>
    </main>
  `;
}
