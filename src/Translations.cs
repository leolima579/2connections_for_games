// Traduções para espanhol (Venezuela) e polonês.
// Cada entrada é: texto em inglês (exatamente igual ao usado em T(...)), espanhol, polonês.
// Se um texto não estiver aqui, L.T mostra o inglês.
// Código compatível com C# 5.

using System.Collections.Generic;

namespace TwoConnectionsForGames
{
    static class Translations
    {
        static readonly Dictionary<string, string> Es = new Dictionary<string, string>();
        static readonly Dictionary<string, string> Pl = new Dictionary<string, string>();

        public static string Get(string lang, string en)
        {
            Dictionary<string, string> d = lang == "es" ? Es : (lang == "pl" ? Pl : null);
            string v;
            if (d != null && en != null && d.TryGetValue(en, out v)) return v;
            return en;
        }

        public static bool Has(string lang, string en)
        {
            Dictionary<string, string> d = lang == "es" ? Es : (lang == "pl" ? Pl : null);
            return d != null && en != null && d.ContainsKey(en);
        }

        static void A(string en, string es, string pl) { Es[en] = es; Pl[en] = pl; }

        static Translations()
        {
            // ---- programa / bandeja
            A("2Connections For Games is already running (look for its icon next to the clock).",
              "2Connections For Games ya está abierto (busca su ícono al lado del reloj).",
              "2Connections For Games jest już uruchomiony (poszukaj jego ikony obok zegara).");
            A("Open", "Abrir", "Otwórz");
            A("Exit (turns everything back to Wi-Fi)", "Salir (todo vuelve al Wi-Fi)", "Zakończ (wszystko wraca na Wi-Fi)");
            A("Still running here. Double-click the icon to open.",
              "Sigo funcionando aquí. Haz doble clic en el ícono para abrir.",
              "Nadal działam w tle. Kliknij dwukrotnie ikonę, aby otworzyć.");
            A("Language: English", "Idioma: Español", "Język: Polski");
            A("Language", "Idioma", "Język");

            // ---- modos
            A("Parachute", "Paracaídas", "Spadochron");
            A("Shield", "Escudo", "Tarcza");
            A("Shield Mode", "Modo Escudo", "Tryb Tarcza");
            A("Parachute Mode", "Modo Paracaídas", "Tryb Spadochron");
            A("Start Shield", "Activar Escudo", "Uruchom Tarczę");
            A("Stop Shield", "Detener Escudo", "Zatrzymaj Tarczę");
            A("Start Parachute", "Activar Paracaídas", "Uruchom Spadochron");
            A("Stop Parachute", "Detener Paracaídas", "Zatrzymaj Spadochron");
            A("Start automatically when the phone connects",
              "Activar automáticamente al conectar el celular",
              "Uruchamiaj automatycznie po podłączeniu telefonu");

            // ---- abas
            A("Programs", "Programas", "Programy");
            A("Mode", "Modo", "Tryb");
            A("Data usage", "Consumo de datos", "Zużycie danych");
            A("Connections", "Conexiones", "Połączenia");
            A("Suggestions", "Sugerencias", "Sugestie");

            // ---- aba Programas
            A("Check the programs that should use the phone's internet.",
              "Marca los programas que deben usar el internet del celular.",
              "Zaznacz programy, które mają korzystać z internetu z telefonu.");
            A("Program", "Programa", "Program");
            A("Window", "Ventana", "Okno");
            A("Status", "Estado", "Stan");
            A("Refresh list", "Actualizar lista", "Odśwież listę");
            A("●  running", "●  abierto", "●  uruchomiony");
            A("closed", "cerrado", "zamknięty");
            A("★  Suggested (", "★  Sugeridos (", "★  Sugerowane (");
            A("Other programs (", "Otros programas (", "Inne programy (");
            A("Checked: ", "Marcado: ", "Zaznaczono: ");
            A("Unchecked: ", "Desmarcado: ", "Odznaczono: ");
            A("Suggested program found: ", "Programa sugerido encontrado: ", "Znaleziono sugerowany program: ");
            A("Checked automatically.", "Marcado automáticamente.", "Zaznaczono automatycznie.");

            // ---- aba Modo
            A("Checked games ALWAYS use the phone's internet.\n" +
              "Wi-Fi can fluctuate all it wants: the game won't notice.",
              "Los juegos marcados usan SIEMPRE el internet del celular.\n" +
              "El Wi-Fi puede fallar todo lo que quiera: el juego ni se entera.",
              "Zaznaczone gry ZAWSZE korzystają z internetu z telefonu.\n" +
              "Wi-Fi może się wahać do woli: gra tego nie odczuje.");
            A("The phone stays on standby, using no data.\n" +
              "If the Wi-Fi internet drops, checked games switch to the phone instantly\n" +
              "and go back to Wi-Fi once it is stable again.",
              "El celular queda en reserva, sin gastar datos.\n" +
              "Si se cae el internet del Wi-Fi, los juegos marcados pasan al celular al instante\n" +
              "y vuelven al Wi-Fi cuando se estabilice.",
              "Telefon czeka w gotowości i nie zużywa danych.\n" +
              "Jeśli internet przez Wi-Fi padnie, zaznaczone gry od razu przełączą się na telefon\n" +
              "i wrócą na Wi-Fi, gdy połączenie znów będzie stabilne.");
            A("Parachute settings", "Ajustes del Paracaídas", "Ustawienia Spadochronu");
            A("When the parachute opens, the game may disconnect once (the old connection was on the Wi-Fi that dropped).\n" +
              "Log in again and it will go through the phone. Switching back to Wi-Fi does not drop the game:\n" +
              "it stays on the phone until you log in again.",
              "Cuando se abre el paracaídas, el juego puede desconectarse una vez (la conexión anterior iba por el Wi-Fi que se cayó).\n" +
              "Vuelve a iniciar sesión y entrará por el celular. Al regresar al Wi-Fi el juego no se cae:\n" +
              "sigue en el celular hasta que vuelvas a iniciar sesión.",
              "Gdy spadochron się otworzy, gra może raz się rozłączyć (stare połączenie szło przez Wi-Fi, które padło).\n" +
              "Zaloguj się ponownie, a gra połączy się przez telefon. Powrót na Wi-Fi nie rozłącza gry:\n" +
              "zostaje ona na telefonie aż do ponownego zalogowania.");
            A("Consider Wi-Fi down after", "Considerar el Wi-Fi caído después de", "Uznaj Wi-Fi za niedostępne po");
            A("failed checks in a row (1 check per second)",
              "pruebas seguidas sin respuesta (1 prueba por segundo)",
              "nieudanych testach z rzędu (1 test na sekundę)");
            A("Go back to Wi-Fi after", "Volver al Wi-Fi después de", "Wróć na Wi-Fi po");
            A("seconds of stable Wi-Fi", "segundos con el Wi-Fi estable", "sekundach stabilnego Wi-Fi");
            A("Automatic (detect)", "Automático (detectar)", "Automatycznie (wykryj)");
            A("Phone adapter:", "Adaptador del celular:", "Karta sieciowa telefonu:");
            A("Parachute Mode selected: the phone stays on standby and only kicks in if the Wi-Fi drops.",
              "Modo Paracaídas seleccionado: el celular queda en reserva y solo entra si se cae el Wi-Fi.",
              "Wybrano Tryb Spadochron: telefon czeka w gotowości i włącza się tylko, gdy padnie Wi-Fi.");
            A("Shield Mode selected: games always go through the phone.",
              "Modo Escudo seleccionado: los juegos siempre van por el celular.",
              "Wybrano Tryb Tarcza: gry zawsze idą przez telefon.");
            A("✖  Wi-Fi disconnected", "✖  Wi-Fi desconectado", "✖  Wi-Fi rozłączone");
            A("✖  Wi-Fi has no internet ({0} failed checks)",
              "✖  El Wi-Fi no tiene internet ({0} pruebas sin respuesta)",
              "✖  Wi-Fi bez internetu (nieudane testy: {0})");
            A("⚠  Wi-Fi unstable ({0} failed check(s))",
              "⚠  Wi-Fi inestable ({0} prueba(s) sin respuesta)",
              "⚠  Wi-Fi niestabilne (nieudane testy: {0})");
            A("✔  Wi-Fi online", "✔  Wi-Fi con internet", "✔  Wi-Fi z internetem");
            A("Checking Wi-Fi...", "Probando el Wi-Fi...", "Sprawdzam Wi-Fi...");
            A("      Parachute: OPEN (games on the phone)",
              "      Paracaídas: ABIERTO (juegos en el celular)",
              "      Spadochron: OTWARTY (gry na telefonie)");
            A("      Parachute: standby", "      Paracaídas: en espera", "      Spadochron: w gotowości");
            A("Drops detected this session: ", "Caídas detectadas en esta sesión: ", "Wykryte zaniki w tej sesji: ");
            A("  ·  last at ", "  ·  la última a las ", "  ·  ostatni o ");

            // ---- paraquedas
            A("PARACHUTE OPEN: the Wi-Fi internet dropped. Moving games to the phone.",
              "PARACAÍDAS ABIERTO: se cayó el internet del Wi-Fi. Pasando los juegos al celular.",
              "SPADOCHRON OTWARTY: internet przez Wi-Fi padł. Przenoszę gry na telefon.");
            A("Warning: the phone is not connected, there is nowhere to go!",
              "Atención: el celular no está conectado, ¡no hay a dónde pasar!",
              "Uwaga: telefon nie jest podłączony, nie ma na co się przełączyć!");
            A("Parachute open", "Paracaídas abierto", "Spadochron otwarty");
            A("Wi-Fi dropped. Games moved to the phone's internet.",
              "Se cayó el Wi-Fi. Los juegos pasaron al internet del celular.",
              "Wi-Fi padło. Gry przeszły na internet z telefonu.");
            A("Wi-Fi dropped, but the phone is not connected.",
              "Se cayó el Wi-Fi, pero el celular no está conectado.",
              "Wi-Fi padło, ale telefon nie jest podłączony.");
            A("Wi-Fi is stable again: parachute closed. New connections go back to Wi-Fi " +
              "(a game already connected stays on the phone until you log in again).",
              "El Wi-Fi está estable otra vez: paracaídas cerrado. Las conexiones nuevas vuelven al Wi-Fi " +
              "(un juego ya conectado sigue en el celular hasta que vuelvas a iniciar sesión).",
              "Wi-Fi znów jest stabilne: spadochron zamknięty. Nowe połączenia wracają na Wi-Fi " +
              "(gra, która jest już połączona, zostaje na telefonie aż do ponownego zalogowania).");
            A("Parachute closed", "Paracaídas cerrado", "Spadochron zamknięty");
            A("Wi-Fi is back and stable.", "El Wi-Fi volvió y está estable.", "Wi-Fi wróciło i jest stabilne.");

            // ---- aba Consumo
            A("Reset clients", "Reiniciar clientes", "Wyzeruj klientów");
            A("Per-client counters reset (today/month totals are kept).",
              "Contadores por cliente reiniciados (los totales de hoy y del mes se mantienen).",
              "Wyzerowano liczniki klientów (sumy z dziś i z miesiąca zostają).");
            A("Client (window)", "Cliente (ventana)", "Klient (okno)");
            A("Now", "Ahora", "Teraz");
            A("Last minute", "Último minuto", "Ostatnia minuta");
            A("Last hour", "Última hora", "Ostatnia godzina");
            A("Avg per hour", "Promedio por hora", "Średnio na godzinę");
            A("Total", "Total", "Razem");
            A("today ", "hoy ", "dziś ");
            A("this month ", "este mes ", "w tym miesiącu ");
            A("Phone disconnected", "Celular desconectado", "Telefon odłączony");
            A("Phone (measured at the adapter):  now ", "Celular (medido en el adaptador):  ahora ",
              "Telefon (pomiar na karcie sieciowej):  teraz ");
            A("  (closed)", "  (cerrado)", "  (zamknięty)");
            A("calculating...", "calculando...", "obliczanie...");
            A("No clients on the phone", "No hay clientes en el celular", "Brak klientów na telefonie");
            A("All clients", "Todos los clientes", "Wszyscy klienci");
            A("Warning: Windows did not allow per-connection counting; per-client usage may stay at zero.",
              "Aviso: Windows no permitió contar por conexión; el consumo por cliente puede quedarse en cero.",
              "Ostrzeżenie: Windows nie pozwolił liczyć danych dla każdego połączenia; zużycie klientów może pozostać zerowe.");
            A("Counting data usage for: ", "Contando el consumo de: ", "Liczę zużycie danych dla: ");

            // ---- aba Conexões
            A("Server", "Servidor", "Serwer");
            A("Route", "Sale por", "Trasa");
            A("Phone (log in again to return to Wi-Fi)",
              "Celular (vuelve a iniciar sesión para regresar al Wi-Fi)",
              "Telefon (zaloguj się ponownie, aby wrócić na Wi-Fi)");
            A("Phone ✔", "Celular ✔", "Telefon ✔");
            A("Wi-Fi: log out and back in to the game",
              "Wi-Fi: cierra sesión y vuelve a entrar al juego",
              "Wi-Fi: wyloguj się i zaloguj ponownie do gry");
            A("Wi-Fi (off)", "Wi-Fi (desactivado)", "Wi-Fi (wyłączone)");
            A("Wi-Fi (Parachute on standby)", "Wi-Fi (Paracaídas en espera)", "Wi-Fi (Spadochron w gotowości)");
            A("Wi-Fi (creating route...)", "Wi-Fi (creando ruta...)", "Wi-Fi (tworzę trasę...)");
            A("No connections from checked programs right now",
              "No hay conexiones de los programas marcados en este momento",
              "Brak połączeń zaznaczonych programów w tej chwili");

            // ---- aba Sugestões
            A("Programs whose name or window title contains one of these names show up first\n" +
              "in the Programs tab, under \"★ Suggested\".",
              "Los programas cuyo nombre o título de ventana contenga uno de estos nombres salen primero\n" +
              "en la pestaña Programas, en el grupo \"★ Sugeridos\".",
              "Programy, których nazwa lub tytuł okna zawiera jedną z tych nazw, pojawiają się na górze\n" +
              "karty Programy, w grupie \"★ Sugerowane\".");
            A("Add", "Agregar", "Dodaj");
            A("Remove selected", "Quitar seleccionado", "Usuń zaznaczone");
            A("Restore defaults", "Restaurar predeterminados", "Przywróć domyślne");
            A("Suggestion removed: ", "Sugerencia eliminada: ", "Usunięto sugestię: ");
            A("Suggestion added: ", "Sugerencia agregada: ", "Dodano sugestię: ");
            A("Default suggestions restored.", "Sugerencias predeterminadas restauradas.", "Przywrócono domyślne sugestie.");
            A("Check suggested programs\nautomatically when opened",
              "Marcar los programas sugeridos\nautomáticamente al abrirlos",
              "Zaznaczaj sugerowane programy\nautomatycznie po uruchomieniu");
            A("New name:", "Nombre nuevo:", "Nowa nazwa:");

            // ---- registro / estado
            A("started", "iniciado", "uruchomiony");
            A("Settings in ", "Configuración en ", "Ustawienia w ");
            A("Error: ", "Error: ", "Błąd: ");
            A("Phone disconnected. Programs go back to Wi-Fi.",
              "Celular desconectado. Los programas vuelven a usar el Wi-Fi.",
              "Telefon odłączony. Programy wracają na Wi-Fi.");
            A("Phone connection changed, rebuilding routes.",
              "La conexión del celular cambió, rehaciendo las rutas.",
              "Połączenie telefonu się zmieniło, odtwarzam trasy.");
            A("Phone detected: ", "Celular detectado: ", "Wykryto telefon: ");
            A("Phone set as secondary connection: the rest of the PC stays on Wi-Fi.",
              "Celular configurado como conexión secundaria: el resto de la computadora sigue en el Wi-Fi.",
              "Telefon ustawiony jako połączenie pomocnicze: reszta komputera zostaje na Wi-Fi.");
            A("Warning: could not change the phone's priority: ",
              "Aviso: no se pudo cambiar la prioridad del celular: ",
              "Ostrzeżenie: nie udało się zmienić priorytetu telefonu: ");
            A("Starting automatically (option checked).",
              "Activando automáticamente (opción marcada).",
              "Uruchamiam automatycznie (opcja zaznaczona).");
            A("New server for ", "Servidor nuevo de ", "Nowy serwer dla ");
            A("Check at least one program in the Programs tab.",
              "Marca al menos un programa en la pestaña Programas.",
              "Zaznacz co najmniej jeden program na karcie Programy.");
            A("Parachute Mode on for: ", "Modo Paracaídas activado para: ", "Tryb Spadochron włączony dla: ");
            A(". Phone on standby until the Wi-Fi drops.",
              ". Celular en espera hasta que se caiga el Wi-Fi.",
              ". Telefon czeka w gotowości, dopóki Wi-Fi nie padnie.");
            A("Shield Mode on for: ", "Modo Escudo activado para: ", "Tryb Tarcza włączony dla: ");
            A("Waiting for the phone to be connected via USB...",
              "Esperando que conectes el celular por USB...",
              "Czekam na podłączenie telefonu przez USB...");
            A("Parachute off. Everything is back on Wi-Fi.",
              "Paracaídas desactivado. Todo volvió al Wi-Fi.",
              "Spadochron wyłączony. Wszystko wróciło na Wi-Fi.");
            A("Shield off. Everything is back on Wi-Fi.",
              "Escudo desactivado. Todo volvió al Wi-Fi.",
              "Tarcza wyłączona. Wszystko wróciło na Wi-Fi.");
            A("Route removed: ", "Ruta eliminada: ", "Usunięto trasę: ");
            A("Route created: ", "Ruta creada: ", "Utworzono trasę: ");
            A(" → phone", " → celular", " → telefon");
            A("Failed to create route for ", "No se pudo crear la ruta para ", "Nie udało się utworzyć trasy dla ");
            A("{0} route(s) removed.", "{0} ruta(s) eliminada(s).", "Usunięte trasy: {0}.");

            // ---- topo
            A("●  Connect your phone via USB and turn on USB tethering",
              "●  Conecta el celular por USB y activa el anclaje USB",
              "●  Podłącz telefon przez USB i włącz tethering USB");
            A("Android: Settings › Connections › Mobile Hotspot and Tethering › USB tethering\n" +
              "iPhone: Settings › Personal Hotspot › Allow Others to Join (requires Apple Devices / iTunes)",
              "Android: Configuración › Conexiones › Hotspot y anclaje a red › Anclaje a red USB\n" +
              "iPhone: Configuración › Compartir Internet › Permitir a otros conectarse (requiere Dispositivos Apple / iTunes)",
              "Android: Ustawienia › Połączenia › Hotspot mobilny i tethering › Tethering USB\n" +
              "iPhone: Ustawienia › Hotspot osobisty › Pozwalaj innym na łączenie (wymaga Urządzeń Apple / iTunes)");
            A("●  Phone connected", "●  Celular conectado", "●  Telefon podłączony");
            A("Rest of the PC uses:  ", "El resto de la computadora sale por:  ", "Reszta komputera korzysta z:  ");
            A("Rest of the PC: no other connection found (if Wi-Fi drops, everything uses the phone)",
              "Resto de la computadora: no se encontró otra conexión (si se cae el Wi-Fi, todo usa el celular)",
              "Reszta komputera: nie znaleziono innego połączenia (jeśli Wi-Fi padnie, wszystko pójdzie przez telefon)");
            A("Off", "Desactivado", "Wyłączone");
            A(": off", ": desactivado", ": wyłączony");
            A("On: waiting for the phone", "Activo: esperando el celular", "Włączone: czekam na telefon");
            A(": waiting for phone", ": esperando el celular", ": czekam na telefon");
            // "Shield on: " + n + " server(s) via phone": em polonês o número vai no fim (sem plural com parênteses)
            A("Shield on: ", "Escudo activo: ", "Tarcza aktywna · serwery przez telefon: ");
            A(" server(s) via phone", " servidor(es) por el celular", "");
            A("Shield on (", "Escudo activo (", "Tarcza aktywna (trasy: ");
            A(" routes)", " rutas)", ")");
            A("Parachute OPEN: games on the phone", "Paracaídas ABIERTO: juegos en el celular", "Spadochron OTWARTY: gry na telefonie");
            A("Parachute OPEN", "Paracaídas ABIERTO", "Spadochron OTWARTY");
            A("Parachute on standby: games on Wi-Fi", "Paracaídas en espera: juegos en el Wi-Fi", "Spadochron w gotowości: gry na Wi-Fi");
            A("Parachute on standby", "Paracaídas en espera", "Spadochron w gotowości");
            A("⚠  Wi-Fi dropped: if the game disconnected, log in again (it will now go through the phone).",
              "⚠  Se cayó el Wi-Fi: si el juego se desconectó, vuelve a iniciar sesión (ahora entrará por el celular).",
              "⚠  Wi-Fi padło: jeśli gra się rozłączyła, zaloguj się ponownie (teraz połączy się przez telefon).");
            A("⚠  {0} connection(s) started before the route existed. Log out and back in to the game.",
              "⚠  {0} conexión(es) empezaron antes de que existiera la ruta. Cierra sesión y vuelve a entrar al juego.",
              "⚠  Połączenia sprzed utworzenia trasy: {0}. Wyloguj się i zaloguj ponownie do gry.");
            A("All good: the game is using the phone's internet.",
              "Todo bien: el juego está usando el internet del celular.",
              "Wszystko w porządku: gra korzysta z internetu z telefonu.");

            // ---- fechar
            A("Shield is on. Closing puts everything back on Wi-Fi.",
              "El Escudo está activo. Si cierras, todo vuelve al Wi-Fi.",
              "Tarcza jest włączona. Zamknięcie przywróci wszystko na Wi-Fi.");
            A("Parachute is on. Closing puts everything back on Wi-Fi.",
              "El Paracaídas está activo. Si cierras, todo vuelve al Wi-Fi.",
              "Spadochron jest włączony. Zamknięcie przywróci wszystko na Wi-Fi.");
            A("Yes: close anyway\n" +
              "No: minimize next to the clock (keeps working)",
              "Sí: cerrar de todas formas\n" +
              "No: minimizar al lado del reloj (sigue funcionando)",
              "Tak: zamknij mimo to\n" +
              "Nie: zminimalizuj obok zegara (działa dalej)");
        }
    }
}
