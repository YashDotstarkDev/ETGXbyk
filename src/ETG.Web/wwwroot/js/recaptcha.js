/**
 * Loads the Google reCAPTCHA script dynamically if not already loaded.
 * Supports both v2 and v3 based on the version parameter.
 * @param {string} siteKey
 * @param {string} version - "2" or "3"
 * @returns {Promise<void>}
 */
function loadGoogleRecaptchaScript(siteKey, version = "3") {
  return new Promise((resolve) => {
    if (version === "2") {
      if (window.grecaptcha && typeof window.grecaptcha.getResponse === "function") {
        resolve();
        return;
      }
    } else {
      if (window.grecaptcha && typeof window.grecaptcha.execute === "function") {
        resolve();
        return;
      }
    }

    if (!siteKey && version !== "2") {
      resolve();
      return;
    }

    const existingScript = document.querySelector('script[src*="google.com/recaptcha/api.js"]');
    if (existingScript) {
      if (window.grecaptcha) {
        if (typeof window.grecaptcha.ready === "function") {
          window.grecaptcha.ready(() => resolve());
        } else {
          resolve();
        }
      } else {
        existingScript.addEventListener("load", () => {
          if (window.grecaptcha && typeof window.grecaptcha.ready === "function") {
            window.grecaptcha.ready(() => resolve());
          } else {
            resolve();
          }
        });
      }
      return;
    }

    const script = document.createElement("script");
    script.src = version === "2"
      ? "https://www.google.com/recaptcha/api.js"
      : `https://www.google.com/recaptcha/api.js?render=${encodeURIComponent(siteKey)}`;
    script.async = true;
    script.defer = true;
    script.onload = () => {
      console.debug("[reCAPTCHA] Google reCAPTCHA script loaded successfully.");
      if (window.grecaptcha && typeof window.grecaptcha.ready === "function") {
        window.grecaptcha.ready(() => resolve());
      } else {
        resolve();
      }
    };
    script.onerror = (e) => {
      console.error("[reCAPTCHA] Failed to load Google reCAPTCHA script from Google servers. Verify your network, firewall, or ad-blocker.", e);
      resolve();
    };
    document.head.appendChild(script);
  });
}

/**
 * Validates reCAPTCHA and returns the token.
 * Supports both reCAPTCHA v2 (checkbox) and v3 (invisible/score-based).
 * @param {string} action - The reCAPTCHA action name (e.g. 'contact_us_submit')
 * @param {string} [siteKey] - Optional Google site key. Falls back to DOM data attributes or meta tag.
 * @returns {Promise<string>} Token string, or empty string if disabled/not completed.
 */
export async function validateCaptcha(action = "submit", siteKey = "") {
  let resolvedSiteKey = siteKey;
  let version = "3";

  // Check version from DOM
  const versionEl = document.querySelector('[data-version]');
  if (versionEl) {
    version = versionEl.getAttribute('data-version') || "3";
  } else if (document.querySelector('.g-recaptcha')) {
    version = "2";
  }

  if (!resolvedSiteKey) {
    const meta = document.querySelector('meta[name="captchaSiteKey"]');
    if (meta instanceof HTMLMetaElement && meta.content) {
      resolvedSiteKey = meta.content;
    }
  }

  if (!resolvedSiteKey) {
    const el = document.querySelector('[data-site-key], [data-sitekey]');
    if (el) {
      resolvedSiteKey = el.getAttribute('data-site-key') || el.getAttribute('data-sitekey') || "";
    }
  }

  // If no site key is configured (e.g. dev environment), resolve empty token gracefully
  if (!resolvedSiteKey) {
    console.warn("[reCAPTCHA] No SiteKey found in DOM or parameters. Captcha validation skipped.");
    return "";
  }

  try {
    await loadGoogleRecaptchaScript(resolvedSiteKey, version);

    const grecaptcha = window.grecaptcha;
    if (!grecaptcha) {
      console.error("[reCAPTCHA] window.grecaptcha is undefined after loading script. Ad-blocker or network error likely.");
      return "";
    }

    // For reCAPTCHA v2 (Checkbox)
    if (version === "2") {
      if (typeof grecaptcha.getResponse === "function") {
        const response = grecaptcha.getResponse() || "";
        if (!response) {
          console.warn("[reCAPTCHA] reCAPTCHA v2 checkbox has not been completed by the user.");
        }
        return response;
      }
      return "";
    }

    // For reCAPTCHA v3 (Invisible)
    if (typeof grecaptcha.execute !== "function") {
      console.error("[reCAPTCHA] grecaptcha.execute is not a function. Possible version mismatch.");
      return "";
    }

    return await new Promise((resolve) => {
      grecaptcha.ready(async () => {
        try {
          console.debug("[reCAPTCHA] Executing grecaptcha for action: '" + action + "' (SiteKey: " + resolvedSiteKey.substring(0, 8) + "...)");
          const token = await grecaptcha.execute(resolvedSiteKey, { action });
          if (!token) {
            console.warn("[reCAPTCHA] grecaptcha.execute returned empty token for action: '" + action + "'.");
          } else {
            console.debug("[reCAPTCHA] Successfully generated token (length: " + token.length + ") for action: '" + action + "'.");
          }
          resolve(token || "");
        } catch (err) {
          console.error("[reCAPTCHA] grecaptcha.execute threw an error for action '" + action + "':", err);
          resolve("");
        }
      });
    });
  } catch (err) {
    console.error("[reCAPTCHA] Unexpected error during validateCaptcha:", err);
    return "";
  }
}

/**
 * Attaches reCAPTCHA handling to a form submit lifecycle.
 */
export function initCaptcha({
  formElemID,
  fieldElemID,
  fieldName = "g-recaptcha-response",
  actionName = "submit",
  siteKey = "",
  version = "",
  onValidate = () => true,
  onSubmit = () => {}
}) {
  const formEl =
    (formElemID ? document.getElementById(formElemID) || document.querySelector(`#${formElemID}`) : null) ||
    (fieldElemID ? document.getElementById(fieldElemID)?.closest("form") : null) ||
    document.querySelector(`input[name="${fieldName}"]`)?.closest("form") ||
    document.querySelector(".recaptcha, .g-recaptcha")?.closest("form");

  if (!(formEl instanceof HTMLFormElement)) {
    return;
  }

  let resolvedVersion = version;
  if (!resolvedVersion) {
    resolvedVersion =
      formEl.querySelector('[data-version]')?.getAttribute('data-version') ||
      (formEl.querySelector('.g-recaptcha') ? "2" : "3");
  }

  // Resolve site key if not provided directly
  let resolvedSiteKey = siteKey;
  if (!resolvedSiteKey) {
    resolvedSiteKey =
      formEl.querySelector('[data-site-key]')?.getAttribute('data-site-key') ||
      formEl.querySelector('[data-sitekey]')?.getAttribute('data-sitekey') ||
      document.querySelector('[data-site-key], [data-sitekey]')?.getAttribute('data-site-key') ||
      document.querySelector('meta[name="captchaSiteKey"]')?.getAttribute('content') ||
      "";
  }

  // Pre-load reCAPTCHA script in the background so it's ready when user submits
  if (resolvedSiteKey) {
    loadGoogleRecaptchaScript(resolvedSiteKey, resolvedVersion);
  }

  formEl.addEventListener("submit", async function (event) {
    // 1. Run client-side validation first
    if (typeof onValidate === "function" && !onValidate(formEl)) {
      event.preventDefault();
      return;
    }

    // 2. Prevent default to fetch the token
    event.preventDefault();

    let tokenInput = formEl.querySelector(`[name="${fieldName}"]`);
    if (!tokenInput && fieldElemID) {
      tokenInput = document.getElementById(fieldElemID);
    }

    const actionInput =
      formEl.querySelector('[name="g-recaptcha-action"]') ||
      document.getElementById("recaptchaAction");
    if (actionInput && actionName) {
      actionInput.value = actionName;
    }

    // 3. Fetch token via validateCaptcha
    const token = await validateCaptcha(actionName, resolvedSiteKey);

    if (tokenInput && token) {
      tokenInput.value = token;
    }

    // 4. Trigger the custom submit callback or standard form submit
    formEl.dispatchEvent(new CustomEvent("captchaReady", { detail: { token, action: actionName, version: resolvedVersion } }));

    if (typeof onSubmit === "function") {
      onSubmit(event, token);
    } else {
      HTMLFormElement.prototype.submit.call(formEl);
    }
  });
}

// Make accessible on window object for standard script tags
if (typeof window !== "undefined") {
  window.validateCaptcha = validateCaptcha;
  window.initCaptcha = initCaptcha;
}
