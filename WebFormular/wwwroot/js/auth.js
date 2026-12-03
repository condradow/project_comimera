async function getAntiforgeryToken() {
    const tokenResponse = await fetch(
        "/auth/antiforgery",
        { credentials: "same-origin" }
    );

    if (!tokenResponse.ok)
        throw new Error("Antiforgery-Token konnte nicht geladen werden");

    const { token } = await tokenResponse.json();
    return token;
}

async function postJson(url, payload) {
    const token = await getAntiforgeryToken();

    return await fetch(url, {
        method: "POST",
        credentials: "same-origin",
        headers: {
            "Content-Type": "application/json",
            "RequestVerificationToken": token
        },
        body: JSON.stringify(payload)
    });
}

export async function login(username, password) {
    const response = await postJson("/auth/login", {
        username: username,
        password: password
    });

    if (response.status === 401)
        return false;

    if (!response.ok)
        throw new Error(`Login fehlgeschlagen: ${response.status}`);

    return true;
}

// Gibt null zurück, wenn die Registrierung geklappt hat (Benutzer ist danach angemeldet),
// sonst die Fehlermeldung vom Server.
export async function signup(username, email, password) {
    const response = await postJson("/auth/signup", {
        username: username,
        email: email || null,
        password: password
    });

    if (response.ok)
        return null;

    try {
        const problem = await response.json();
        if (problem && problem.title)
            return problem.title;
    } catch {
        // keine JSON-Antwort (z. B. 400 bei ungültigem Antiforgery-Token)
    }

    return `Registrierung fehlgeschlagen: ${response.status}`;
}

export async function logout() {
    const response = await postJson("/auth/logout", null);

    // 401 = Sitzung war schon abgelaufen
    if (!response.ok && response.status !== 401)
        throw new Error(`Abmelden fehlgeschlagen: ${response.status}`);
}
