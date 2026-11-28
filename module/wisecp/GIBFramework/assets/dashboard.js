(() => {
    const root = document.getElementById("gibframework-app");
    if (!root) return;

    // Tam sayfa: modül ekranını <body>'nin doğrudan altına taşı.
    if (root.parentElement !== document.body) document.body.appendChild(root);
    document.documentElement.classList.add("gf-open");

    // Gönderim sırasında düğmeyi kilitle (çift tıklamayı önler).
    for (const form of root.querySelectorAll("form[data-gib-busy]")) {
        const button = form.querySelector("button[type='submit']");
        if (!button) continue;
        const label = button.querySelector("span");
        const original = label ? label.textContent : "";
        form.addEventListener("submit", () => {
            button.disabled = true;
            if (label && button.dataset.busyLabel) label.textContent = button.dataset.busyLabel;
        });
        window.addEventListener("pageshow", () => {
            button.disabled = false;
            if (label) label.textContent = original;
        });
    }

    // Bildirim adresini panoya kopyala.
    for (const button of root.querySelectorAll("[data-gib-copy]")) {
        button.addEventListener("click", async () => {
            const input = root.querySelector(button.dataset.gibCopy);
            const label = button.querySelector("span");
            if (!input || !label) return;
            try {
                await navigator.clipboard.writeText(input.value);
            } catch {
                input.select();
                document.execCommand("copy");
            }
            label.textContent = "Kopyalandı";
            setTimeout(() => { label.textContent = "Kopyala"; }, 1800);
        });
    }

    // Çoklu ödeme yöntemi seçimi & özel değer ekleme
    for (const box of root.querySelectorAll("[data-gf-multi]")) {
        const hidden = box.querySelector("input[type='hidden']");
        const chipsEl = box.querySelector("[data-gf-chips]");
        const selectEl = box.querySelector("select[data-gf-select]");
        const addInput = box.querySelector("input[data-gf-add-input]");
        const addBtn = box.querySelector("button[data-gf-add-btn]");
        if (!hidden || !chipsEl) continue;

        let labels = {};
        try {
            labels = JSON.parse(box.getAttribute("data-gf-labels") || "{}") || {};
        } catch {
            labels = {};
        }

        const parseValues = () => (hidden.value || "")
            .split(/[\n,;]+/)
            .map((v) => v.trim())
            .filter(Boolean);

        const sync = (vals) => {
            const seen = new Set();
            const unique = [];
            for (const v of vals) {
                const k = v.toLowerCase();
                if (!seen.has(k)) {
                    seen.add(k);
                    unique.push(v);
                }
            }
            hidden.value = unique.join(", ");
            render();
        };

        const render = () => {
            const vals = parseValues();
            chipsEl.innerHTML = "";
            if (vals.length === 0) {
                const empty = document.createElement("span");
                empty.className = "gf-muted";
                empty.textContent = box.getAttribute("data-gf-empty") || "Seçili öğe yok";
                chipsEl.appendChild(empty);
                return;
            }
            for (const v of vals) {
                const chip = document.createElement("span");
                chip.className = "gf-multi-chip";
                const text = document.createElement("span");
                const lbl = labels[v] || "";
                text.textContent = !lbl || lbl === v ? v : (lbl.includes(`(${v})`) ? lbl : `${lbl} (${v})`);
                const rm = document.createElement("button");
                rm.type = "button";
                rm.className = "gf-multi-rm";
                rm.setAttribute("aria-label", `${v} kaldır`);
                rm.textContent = "×";
                rm.addEventListener("click", () => sync(vals.filter((item) => item !== v)));
                chip.appendChild(text);
                chip.appendChild(rm);
                chipsEl.appendChild(chip);
            }
        };

        const addValue = (raw) => {
            const parts = (raw || "").split(/[\n,;]+/).map((s) => s.trim()).filter(Boolean);
            if (parts.length === 0) return;
            sync([...parseValues(), ...parts]);
        };

        if (selectEl) {
            selectEl.addEventListener("change", () => {
                if (selectEl.value) {
                    addValue(selectEl.value);
                    selectEl.value = "";
                }
            });
        }
        if (addBtn && addInput) {
            const commitInput = () => {
                if (addInput.value.trim()) {
                    addValue(addInput.value);
                    addInput.value = "";
                }
            };
            addBtn.addEventListener("click", commitInput);
            addInput.addEventListener("keydown", (e) => {
                if (e.key === "Enter") {
                    e.preventDefault();
                    commitInput();
                }
            });
            const parentForm = box.closest("form");
            if (parentForm) {
                parentForm.addEventListener("submit", commitInput);
            }
        }
        render();
    }

    // Etiketleme Kuralları oluşturucu
    for (const box of root.querySelectorAll("[data-gf-tagrules]")) {
        const hidden = box.querySelector("input[type='hidden']");
        const listEl = box.querySelector("[data-gf-rules-list]");
        const emptyEl = box.querySelector("[data-gf-rules-empty]");
        const headEl = box.querySelector("[data-gf-rules-head]");
        const addBtns = box.querySelectorAll("[data-gf-add-rule]");
        if (!hidden || !listEl || !emptyEl) continue;

        let rules = [];
        try {
            const parsed = JSON.parse(hidden.value || "[]");
            if (Array.isArray(parsed)) rules = parsed;
        } catch {
            rules = [];
        }

        const criteria = [
            ["country", "Fatura adresi ülkesi"],
            ["language", "Müşteri hesap dili"],
            ["currency", "Para birimi"],
            ["payment_method", "Ödeme yöntemi"],
        ];
        const placeholders = {
            country: "Örn: TR veya DE, US",
            language: "Örn: tr, turkish, english",
            currency: "Örn: TRY veya USD, EUR",
            payment_method: "Örn: banktransfer, paytr",
        };

        const sync = () => {
            hidden.value = JSON.stringify(rules);
            emptyEl.hidden = rules.length > 0;
            if (headEl) headEl.hidden = rules.length === 0;
        };

        const render = () => {
            listEl.innerHTML = "";
            rules.forEach((rule, index) => {
                const row = document.createElement("div");
                row.className = "gf-rule-row";

                const sel = document.createElement("select");
                sel.className = "gf-input";
                sel.setAttribute("aria-label", "Kural ölçütü");
                for (const [val, label] of criteria) {
                    const opt = document.createElement("option");
                    opt.value = val;
                    opt.textContent = label;
                    if ((rule.criterion || "country") === val) opt.selected = true;
                    sel.appendChild(opt);
                }

                const valInput = document.createElement("input");
                valInput.className = "gf-input";
                valInput.type = "text";
                valInput.setAttribute("aria-label", "Eşleşen değer");
                valInput.placeholder = placeholders[sel.value] || "Değer (ör. TR)";
                valInput.value = rule.value || "";
                const syncRuleVal = () => {
                    rules[index].value = valInput.value;
                    sync();
                };
                valInput.addEventListener("input", syncRuleVal);
                valInput.addEventListener("change", syncRuleVal);

                sel.addEventListener("change", () => {
                    rules[index].criterion = sel.value;
                    valInput.placeholder = placeholders[sel.value] || "Değer";
                    sync();
                });

                const tagInput = document.createElement("input");
                tagInput.className = "gf-input";
                tagInput.type = "text";
                tagInput.setAttribute("aria-label", "Uygulanacak etiket");
                tagInput.placeholder = "Etiket adı (ör. ihracat)";
                tagInput.value = rule.tag || "";
                const syncRuleTag = () => {
                    rules[index].tag = tagInput.value;
                    sync();
                };
                tagInput.addEventListener("input", syncRuleTag);
                tagInput.addEventListener("change", syncRuleTag);

                const rmBtn = document.createElement("button");
                rmBtn.type = "button";
                rmBtn.className = "gf-btn gf-btn-light gf-btn-sm gf-rule-rm";
                rmBtn.title = "Kuralı sil";
                rmBtn.setAttribute("aria-label", "Kuralı sil");
                rmBtn.innerHTML = '<i class="bi bi-trash3" aria-hidden="true"></i>';
                rmBtn.addEventListener("click", () => {
                    rules.splice(index, 1);
                    render();
                });

                row.appendChild(sel);
                row.appendChild(valInput);
                row.appendChild(tagInput);
                row.appendChild(rmBtn);
                listEl.appendChild(row);
            });
            sync();
        };

        for (const btn of addBtns) {
            btn.addEventListener("click", () => {
                rules.push({ criterion: "country", value: "", tag: "" });
                render();
            });
        }
        render();
    }
})();
