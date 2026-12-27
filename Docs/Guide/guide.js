"use strict";

const search = document.querySelector("input");
const nav = document.querySelector("nav");
const contents = document.getElementById("contents");
const menu = nav.querySelector("button");
const groups = Array.from(document.querySelectorAll("section"), section => {
  const list = document.createElement("div");
  const heading = document.createElement("strong");
  heading.textContent = section.querySelector("h2").textContent;
  list.append(heading);
  contents.append(list);
  const topics = Array.from(section.querySelectorAll("article"), article => {
    const link = document.createElement("a");
    link.href = "#" + article.id;
    link.textContent = article.querySelector("h3").textContent;
    list.append(link);
    const text = [heading.textContent, article.textContent, article.dataset.keywords].join(" ").toLowerCase();
    return { article, link, text };
  });
  return { section, list, topics };
});

function filter() {
  const words = search.value.toLowerCase().trim().split(/\s+/);
  let matches = 0;
  for (const { section, list, topics } of groups) {
    for (const { article, link, text } of topics) {
      const show = words.every(word => text.includes(word));
      article.hidden = link.hidden = !show;
      if (show) matches++;
    }
    section.hidden = list.hidden = topics.every(topic => topic.article.hidden);
  }
  document.querySelector(".intro").hidden = !!search.value;
  document.querySelector("[role=status]").hidden = matches > 0;
}

function updateLocation() {
  if (search.value) {
    search.value = "";
    filter();
    document.getElementById(location.hash.slice(1))?.scrollIntoView();
  }
  for (const link of contents.querySelectorAll("a")) {
    if (link.hash === location.hash) link.setAttribute("aria-current", "location");
    else link.removeAttribute("aria-current");
  }
  const language = document.querySelector(".language");
  language.hash = location.hash;
}

search.addEventListener("input", () => {
  filter();
  window.scrollTo(0, 0);
});
menu.addEventListener("click", () => {
  menu.setAttribute("aria-expanded", menu.getAttribute("aria-expanded") !== "true");
});

// Restore the full guide before the browser scrolls, even for a repeated link.
document.addEventListener("click", event => {
  if (!event.target.closest("a[href^='#']")) return;
  menu.setAttribute("aria-expanded", "false");
  search.value = "";
  filter();
});
window.addEventListener("hashchange", updateLocation);
updateLocation();
search.hidden = nav.hidden = false;
