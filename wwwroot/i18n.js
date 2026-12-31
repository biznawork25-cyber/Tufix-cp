/**
 * Tufix CP Desk — Internationalization (i18n)
 *
 * Provides a small translation layer for the web UI. Languages are stored
 * in-memory and selected via a dropdown in the app header. The user's choice
 * is persisted in localStorage so it survives reloads.
 *
 * Safety note: translations cover interface strings only. They do not enable
 * any real vehicle connectivity, OEM access, or component unlocking. This
 * application remains a simulation and workflow tool.
 */

export const I18n = {
    // Available languages: code => { name, native, rtl }
    languages: {
        en: { name: 'English', native: 'English', rtl: false },
        es: { name: 'Spanish', native: 'Español', rtl: false },
        fr: { name: 'French', native: 'Français', rtl: false },
        de: { name: 'German', native: 'Deutsch', rtl: false },
        pt: { name: 'Portuguese', native: 'Português', rtl: false },
        it: { name: 'Italian', native: 'Italiano', rtl: false },
        nl: { name: 'Dutch', native: 'Nederlands', rtl: false },
        pl: { name: 'Polish', native: 'Polski', rtl: false }
    },

    defaultLang: 'en',
    currentLang: 'en',

    // Translation tables: key => { lang => text }
    strings: {
        // --- App shell / header ---
        appTitle: {
            en: 'Tufix CP Desk',
            es: 'Tufix CP Desk',
            fr: 'Tufix CP Desk',
            de: 'Tufix CP Desk',
            pt: 'Tufix CP Desk',
            it: 'Tufix CP Desk',
            nl: 'Tufix CP Desk',
            pl: 'Tufix CP Desk'
        },
        neuralInterface: {
            en: 'Neural Interface',
            es: 'Interfaz Neural',
            fr: 'Interface neurale',
            de: 'Neuralschnittstelle',
            pt: 'Interface Neural',
            it: 'Interfaccia neurale',
            nl: 'Neurale interface',
            pl: 'Interfejs nerwowy'
        },
        linkEstablishing: {
            en: 'Link establishing…',
            es: 'Estableciendo enlace…',
            fr: 'Établissement du lien…',
            de: 'Verbindung wird hergestellt…',
            pt: 'Estabelecendo ligação…',
            it: 'Stabilimento collegamento…',
            nl: 'Verbinding tot stand brengen…',
            pl: 'Nawiązywanie połączenia…'
        },
        rttLabel: {
            en: 'RTT',
            es: 'RTT',
            fr: 'RTT',
            de: 'RTT',
            pt: 'RTT',
            it: 'RTT',
            nl: 'RTT',
            pl: 'RTT'
        },
        modulesLabel: {
            en: 'Neural modules',
            es: 'Módulos neurales',
            fr: 'Modules neuronaux',
            de: 'Neuralmodule',
            pt: 'Módulos neurais',
            it: 'Moduli neurali',
            nl: 'Neurale modules',
            pl: 'Moduły nerwowe'
        },
        dashboardLabel: {
            en: 'Dashboard',
            es: 'Panel',
            fr: 'Tableau de bord',
            de: 'Dashboard',
            pt: 'Painel',
            it: 'Dashboard',
            nl: 'Dashboard',
            pl: 'Panel sterowania'
        },
        componentsLabel: {
            en: 'Components',
            es: 'Componentes',
            fr: 'Composants',
            de: 'Komponenten',
            pt: 'Componentes',
            it: 'Componenti',
            nl: 'Componenten',
            pl: 'Komponenty'
        },
        diagnosticsLabel: {
            en: 'Diagnostics',
            es: 'Diagnóstico',
            fr: 'Diagnostics',
            de: 'Diagnose',
            pt: 'Diagnóstico',
            it: 'Diagnostica',
            nl: 'Diagnostiek',
            pl: 'Diagnostyka'
        },
        journalLabel: {
            en: 'Journal',
            es: 'Diario',
            fr: 'Journal',
            de: 'Journal',
            pt: 'Diário',
            it: 'Diario',
            nl: 'Journaal',
            pl: 'Dziennik'
        },
        udsLabel: {
            en: 'UDS sessions',
            es: 'Sesiones UDS',
            fr: 'Sessions UDS',
            de: 'UDS-Sitzungen',
            pt: 'Sessões UDS',
            it: 'Sessioni UDS',
            nl: 'UDS-sessies',
            pl: 'Sesje UDS'
        },
        dtcsLabel: {
            en: 'DTC registry',
            es: 'Registro DTC',
            fr: 'Registre DTC',
            de: 'DTC-Register',
            pt: 'Registro DTC',
            it: 'Registro DTC',
            nl: 'DTC-register',
            pl: 'Rejestr DTC'
        },
        simulatorLabel: {
            en: 'Fault injector',
            es: 'Inyector de fallos',
            fr: 'Injecteur de pannes',
            de: 'Fehler-Injektor',
            pt: 'Injetor de falhas',
            it: 'Iniettore di guasti',
            nl: 'Storingsinjector',
            pl: 'Wtryskiwacz błędów'
        },
        auditLabel: {
            en: 'Audit trail',
            es: 'Rastro de auditoría',
            fr: 'Piste d\'audit',
            de: 'Audit-Trail',
            pt: 'Trilha de auditoria',
            it: 'Pista di controllo',
            nl: 'Controlespor',
            pl: 'Ślad audytu'
        },
        terminateLink: {
            en: 'Terminate link',
            es: 'Terminar enlace',
            fr: 'Terminer le lien',
            de: 'Verbindung trennen',
            pt: 'Encerrar ligação',
            it: 'Termina collegamento',
            nl: 'Verbinding verbreken',
            pl: 'Zakończ połączenie'
        },
        versionLabel: {
            en: 'Version',
            es: 'Versión',
            fr: 'Version',
            de: 'Version',
            pt: 'Versão',
            it: 'Versione',
            nl: 'Versie',
            pl: 'Wersja'
        },
        uptimeLabel: {
            en: 'Uptime',
            es: 'Tiempo activo',
            fr: 'Temps de fonctionnement',
            de: 'Laufzeit',
            pt: 'Tempo de atividade',
            it: 'Tempo di attività',
            nl: 'Uitvoertijd',
            pl: 'Czas pracy'
        },
        modeLabel: {
            en: 'Mode',
            es: 'Modo',
            fr: 'Mode',
            de: 'Modus',
            pt: 'Modo',
            it: 'Modalità',
            nl: 'Modus',
            pl: 'Tryb'
        },
        simulationMode: {
            en: 'Simulation',
            es: 'Simulación',
            fr: 'Simulation',
            de: 'Simulation',
            pt: 'Simulação',
            it: 'Simulazione',
            nl: 'Simulatie',
            pl: 'Symulacja'
        },
        logoutLabel: {
            en: 'Terminate link',
            es: 'Cerrar sesión',
            fr: 'Déconnexion',
            de: 'Abmelden',
            pt: 'Sair',
            it: 'Esci',
            nl: 'Uitloggen',
            pl: 'Wyloguj'
        },

        // --- Top bar ---
        safetyNotice: {
            en: 'Service workspace — simulation only — no physical hardware control',
            es: 'Área de servicio — solo simulación — sin control de hardware físico',
            fr: 'Espace de travail — simulation uniquement — aucun contrôle matériel physique',
            de: 'Service-Arbeitsbereich — nur Simulation — keine physische Hardware-Steuerung',
            pt: 'Área de serviço — apenas simulação — sem controle de hardware físico',
            it: 'Area di lavoro — solo simulazione — nessun controllo hardware fisico',
            nl: 'Servicewerkruimte — alleen simulatie — geen fysieke hardwarebesturing',
            pl: 'Obszar usługi — tylko symulacja — brak kontroli sprzętu fizycznego'
        },
        commandPalette: {
            en: 'Command palette (Ctrl+K)',
            es: 'Paleta de comandos (Ctrl+K)',
            fr: 'Palette de commandes (Ctrl+K)',
            de: 'Befehlspalette (Strg+K)',
            pt: 'Paleta de comandos (Ctrl+K)',
            it: 'Tavolozza comandi (Ctrl+K)',
            nl: 'Opdrachtenpalet (Ctrl+K)',
            pl: 'Paleta poleceń (Ctrl+K)'
        },
        rotateCredentials: {
            en: 'Rotate credentials',
            es: 'Rotar credenciales',
            fr: 'Rotation des identifiants',
            de: 'Anmeldeinformationen rotieren',
            pt: 'Rodar credenciais',
            it: 'Ruota credenziali',
            nl: 'Referenties roteren',
            pl: 'Obrot poświadczeń'
        },
        localOnly: {
            en: 'Local only',
            es: 'Solo local',
            fr: 'Local uniquement',
            de: 'Nur lokal',
            pt: 'Apenas local',
            it: 'Solo locale',
            nl: 'Alleen lokaal',
            pl: 'Tylko lokalnie'
        },

        // --- Login screen ---
        neuralLinkEstablished: {
            en: 'Neural link established',
            es: 'Enlace neural establecido',
            fr: 'Lien neural établi',
            de: 'Neuralverbindung hergestellt',
            pt: 'Ligação neural estabelecida',
            it: 'Collegamento neurale stabilito',
            nl: 'Neurale verbinding tot stand gebracht',
            pl: 'Połączenie nerwowe nawiązane'
        },
        initializeSession: {
            en: 'Initialize session',
            es: 'Iniciar sesión',
            fr: 'Initialiser la session',
            de: 'Sitzung initialisieren',
            pt: 'Inicializar sessão',
            it: 'Inizializza sessione',
            nl: 'Sessie initialiseren',
            pl: 'Inicjalizuj sesję'
        },
        username: {
            en: 'Username',
            es: 'Nombre de usuario',
            fr: 'Nom d\'utilisateur',
            de: 'Benutzername',
            pt: 'Nome de usuário',
            it: 'Nome utente',
            nl: 'Gebruikersnaam',
            pl: 'Nazwa użytkownika'
        },
        passcode: {
            en: 'Passcode',
            es: 'Código de acceso',
            fr: 'Code d\'accès',
            de: 'Passcode',
            pt: 'Senha',
            it: 'Passcode',
            nl: 'Toegangsplicht',
            pl: 'Hasło dostępu'
        },
        setupToken: {
            en: 'Setup token',
            es: 'Token de configuración',
            fr: 'Jeton de configuration',
            de: 'Einrichtungs-Token',
            pt: 'Token de configuração',
            it: 'Token di configurazione',
            nl: 'Instellingstoken',
            pl: 'Token konfiguracji'
        },
        adminIdentity: {
            en: 'Admin identity',
            es: 'Identidad de administrador',
            fr: 'Identité admin',
            de: 'Admin-Identität',
            pt: 'Identidade do administrador',
            it: 'Identità amministratore',
            nl: 'Beheerdersidentiteit',
            pl: 'Tożsamość administratora'
        },
        adminPasscode: {
            en: 'Admin passcode',
            es: 'Código de acceso admin',
            fr: 'Code d\'accès admin',
            de: 'Admin-Passcode',
            pt: 'Senha do admin',
            it: 'Passcode admin',
            nl: 'Beheerders-wachtwoord',
            pl: 'Kod dostępu administratora'
        },
        createAdministrator: {
            en: 'Create administrator',
            es: 'Crear administrador',
            fr: 'Créer un administrateur',
            de: 'Administrator erstellen',
            pt: 'Criar administrador',
            it: 'Crea amministratore',
            nl: 'Beheerder aanmaken',
            pl: 'Utwórz administratora'
        },
        firstRunInitialization: {
            en: 'First run initialization',
            es: 'Inicialización primera ejecución',
            fr: 'Initialisation première exécution',
            de: 'Ersteinrichtung',
            pt: 'Inicialização primeira execução',
            it: 'Inizializzazione primo avvio',
            nl: 'Eerste keer instellen',
            pl: 'Inicjalizacja pierwszego uruchomienia'
        },

        // --- Common actions ---
        commit: {
            en: 'Commit',
            es: 'Confirmar',
            fr: 'Valider',
            de: 'Übernehmen',
            pt: 'Confirmar',
            it: 'Conferma',
            nl: 'Bevestigen',
            pl: 'Zatwierdź'
        },
        abort: {
            en: 'Abort',
            es: 'Abortar',
            fr: 'Annuler',
            de: 'Abbrechen',
            pt: 'Cancelar',
            it: 'Annulla',
            nl: 'Annuleren',
            pl: 'Anuluj'
        },
        execute: {
            en: 'Execute',
            es: 'Ejecutar',
            fr: 'Exécuter',
            de: 'Ausführen',
            pt: 'Executar',
            it: 'Esegui',
            nl: 'Uitvoeren',
            pl: 'Wykonaj'
        },
        cancel: {
            en: 'Cancel',
            es: 'Cancelar',
            fr: 'Annuler',
            de: 'Abbrechen',
            pt: 'Cancelar',
            it: 'Annulla',
            nl: 'Annuleren',
            pl: 'Anuluj'
        },
        close: {
            en: 'Close',
            es: 'Cerrar',
            fr: 'Fermer',
            de: 'Schließen',
            pt: 'Fechar',
            it: 'Chiudi',
            nl: 'Sluiten',
            pl: 'Zamknij'
        },
        save: {
            en: 'Save',
            es: 'Guardar',
            fr: 'Enregistrer',
            de: 'Speichern',
            pt: 'Salvar',
            it: 'Salva',
            nl: 'Opslaan',
            pl: 'Zapisz'
        },
        delete: {
            en: 'Delete',
            es: 'Eliminar',
            fr: 'Supprimer',
            de: 'Löschen',
            pt: 'Excluir',
            it: 'Elimina',
            nl: 'Verwijderen',
            pl: 'Usuń'
        },
        edit: {
            en: 'Edit',
            es: 'Editar',
            fr: 'Modifier',
            de: 'Bearbeiten',
            pt: 'Editar',
            it: 'Modifica',
            nl: 'Bewerken',
            pl: 'Edytuj'
        },
        newRecord: {
            en: 'New record',
            es: 'Registro nuevo',
            fr: 'Nouvel enregistrement',
            de: 'Neuer Datensatz',
            pt: 'Novo registro',
            it: 'Nuovo record',
            nl: 'Nieuw record',
            pl: 'Nowy rekord'
        },
        confirmAction: {
            en: 'Confirm action',
            es: 'Confirmar acción',
            fr: 'Confirmer l\'action',
            de: 'Aktion bestätigen',
            pt: 'Confirmar ação',
            it: 'Conferma azione',
            nl: 'Actie bevestigen',
            pl: 'Potwierdź akcję'
        },

        // --- Status badges ---
        statusDraft: {
            en: 'Draft',
            es: 'Borrador',
            fr: 'Brouillon',
            de: 'Entwurf',
            pt: 'Rascunho',
            it: 'Bozza',
            nl: 'Concept',
            pl: 'Szkic'
        },
        statusPending: {
            en: 'Pending',
            es: 'Pendiente',
            fr: 'En attente',
            de: 'Ausstehend',
            pt: 'Pendente',
            it: 'In attesa',
            nl: 'In behandeling',
            pl: 'W toku'
        },
        statusApproved: {
            en: 'Approved',
            es: 'Aprobado',
            fr: 'Approuvé',
            de: 'Genehmigt',
            pt: 'Aprovado',
            it: 'Approvato',
            nl: 'Goedgekeurd',
            pl: 'Zatwierdzone'
        },
        statusClosed: {
            en: 'Closed',
            es: 'Cerrado',
            fr: 'Fermé',
            de: 'Geschlossen',
            pt: 'Fechado',
            it: 'Chiuso',
            nl: 'Gesloten',
            pl: 'Zamknięte'
        },
        statusBlocked: {
            en: 'Blocked',
            es: 'Bloqueado',
            fr: 'Bloqué',
            de: 'Blockiert',
            pt: 'Bloqueado',
            it: 'Bloccato',
            nl: 'Geblokkeerd',
            pl: 'Zablokowane'
        },

        // --- Toast messages ---
        toastSuccess: {
            en: 'Success',
            es: 'Éxito',
            fr: 'Succès',
            de: 'Erfolg',
            pt: 'Sucesso',
            it: 'Successo',
            nl: 'Succes',
            pl: 'Sukces'
        },
        toastError: {
            en: 'Error',
            es: 'Error',
            fr: 'Erreur',
            de: 'Fehler',
            pt: 'Erro',
            it: 'Errore',
            nl: 'Fout',
            pl: 'Błąd'
        },
        toastWarning: {
            en: 'Warning',
            es: 'Advertencia',
            fr: 'Avertissement',
            de: 'Warnung',
            pt: 'Aviso',
            it: 'Avvertenza',
            nl: 'Waarschuwing',
            pl: 'Ostrzeżenie'
        },
        toastInfo: {
            en: 'Information',
            es: 'Información',
            fr: 'Information',
            de: 'Information',
            pt: 'Informação',
            it: 'Informazioni',
            nl: 'Informatie',
            pl: 'Informacja'
        },

        // --- Safety ---
        safetyTitle: {
            en: 'Safety boundaries',
            es: 'Límites de seguridad',
            fr: 'Limites de sécurité',
            de: 'Sicherheitsgrenzen',
            pt: 'Limites de segurança',
            it: 'Limiti di sicurezza',
            nl: 'Veiligheidsgrenzen',
            pl: 'Granice bezpieczeństwa'
        },
        noVehicleConnectivity: {
            en: 'No vehicle bus connection — never connects to CAN, LIN, FlexRay, J2534, ODIS, or any OEM server.',
            es: 'Sin conexión al bus del vehículo — nunca se conecta a CAN, LIN, FlexRay, J2534, ODIS ni a ningún servidor OEM.',
            fr: 'Aucune connexion au bus du véhicule — ne se connecte jamais à CAN, LIN, FlexRay, J2534, ODIS ou à un serveur OEM.',
            de: 'Keine Fahrzeugbus-Verbindung — stellt niemals eine Verbindung zu CAN, LIN, FlexRay, J2534, ODIS oder einem OEM-Server her.',
            pt: 'Sem conexão ao barramento do veículo — nunca se conecta a CAN, LIN, FlexRay, J2534, ODIS ou a qualquer servidor OEM.',
            it: 'Nessuna connessione al bus del veicolo — non si connette mai a CAN, LIN, FlexRay, J2534, ODIS o a un server OEM.',
            nl: 'Geen voertuigbusverbinding — maakt nooit verbinding met CAN, LIN, FlexRay, J2534, ODIS of een OEM-server.',
            pl: 'Brak połączenia z szyną pojazdu — nigdy nie łączy się z CAN, LIN, FlexRay, J2534, ODIS ani żadnym serwerem OEM.'
        },
        simulationOnly: {
            en: 'Simulation mode — no physical ECU / vehicle network / OEM link',
            es: 'Modo simulación — sin ECU física / red de vehículo / enlace OEM',
            fr: 'Mode simulation — aucune ECU physique / réseau véhicule / lien OEM',
            de: 'Simulationsmodus — keine physische ECU / Fahrzeugnetzwerk / OEM-Verbindung',
            pt: 'Modo simulação — sem ECU física / rede do veículo / link OEM',
            it: 'Modalità simulazione — nessuna ECU fisica / rete veicolo / collegamento OEM',
            nl: 'Simulatiemodus — geen fysieke ECU / voertuignetwerk / OEM-link',
            pl: 'Tryb symulacji — brak fizycznej ECU / sieci pojazdu / łącza OEM'
        },

        // --- Language selector ---
        languageLabel: {
            en: 'Language',
            es: 'Idioma',
            fr: 'Langue',
            de: 'Sprache',
            pt: 'Idioma',
            it: 'Lingua',
            nl: 'Taal',
            pl: 'Język'
        },
        // --- Page titles ---
        pageTitleDashboard: {
            en: 'Neural Dashboard',
            es: 'Panel Neural',
            fr: 'Tableau de bord neural',
            de: 'Neurales Dashboard',
            pt: 'Painel Neural',
            it: 'Dashboard neurale',
            nl: 'Neurale dashboard',
            pl: 'Panel nerwowy'
        },
        pageTitleVehicles: {
            en: 'Vehicle Register',
            es: 'Registro de Vehículos',
            fr: 'Registre des véhicules',
            de: 'Fahrzeugregister',
            pt: 'Registro de Veículos',
            it: 'Registro Veicoli',
            nl: 'Voertuigregister',
            pl: 'Rejestr pojazdów'
        },
        pageTitleModules: {
            en: 'Module Inventory',
            es: 'Inventario de Módulos',
            fr: 'Inventaire de modules',
            de: 'Modul-Inventar',
            pt: 'Inventário de Módulos',
            it: 'Inventario Moduli',
            nl: 'Module-inventaris',
            pl: 'Inwentarz modułów'
        },
        pageTitleWorkOrders: {
            en: 'Work Order Board',
            es: 'Tablero de Órdenes de Trabajo',
            fr: 'Tableau des bons de travail',
            de: 'Arbeitsauftrag-Tafel',
            pt: 'Painel de Ordens de Serviço',
            it: 'Bacheca Ordini di Lavoro',
            nl: 'Werkopdrachtbord',
            pl: 'Tablica zleceń'
        },
        pageTitleOwnership: {
            en: 'Ownership Review',
            es: 'Revisión de Propiedad',
            fr: 'Révision de propriété',
            de: 'Eigentumsprüfung',
            pt: 'Revisão de Propriedade',
            it: 'Revisione Proprietà',
            nl: 'Eigendomsbeoordeling',
            pl: 'Weryfikacja własności'
        },
        pageTitleTeam: {
            en: 'Team Accounts',
            es: 'Cuentas del Equipo',
            fr: 'Comptes d\'équipe',
            de: 'Team-Konten',
            pt: 'Contas da Equipe',
            it: 'Account del Team',
            nl: 'Teamaccounts',
            pl: 'Konta zespołu'
        },
        pageTitleReferrals: {
            en: 'Provider Referrals',
            es: 'Remisiones de Proveedores',
            fr: 'Renvois de prestataires',
            de: 'Dienstleister-Überweisungen',
            pt: 'Encaminhamentos de Provedores',
            it: 'Invii ai Fornitori',
            nl: 'Dienstverlener-verwijzingen',
            pl: 'Kierowania do dostawców'
        },
        pageTitleSimulator: {
            en: 'Fault Injector',
            es: 'Inyector de Fallos',
            fr: 'Injecteur de pannes',
            de: 'Fehler-Injektor',
            pt: 'Injetor de Falhas',
            it: 'Iniettore di Guasti',
            nl: 'Storingsinjector',
            pl: 'Wtryskiwacz błędów'
        },
        pageTitleAudit: {
            en: 'Audit Trail',
            es: 'Rastro de Auditoría',
            fr: 'Piste d\'audit',
            de: 'Audit-Trail',
            pt: 'Trilha de Auditoria',
            it: 'Pista di Controllo',
            nl: 'Controlespor',
            pl: 'Ślad audytu'
        },
        pageTitleSafety: {
            en: 'Safety Boundaries',
            es: 'Límites de Seguridad',
            fr: 'Limites de Sécurité',
            de: 'Sicherheitsgrenzen',
            pt: 'Limites de Segurança',
            it: 'Limiti di Sicurezza',
            nl: 'Veiligheidsgrenzen',
            pl: 'Granice bezpieczeństwa'
        }
    },

    // Initialize: load saved language or default, apply RTL if needed
    init() {
        const saved = localStorage.getItem('tufix-lang');
        if (saved && this.languages[saved]) {
            this.currentLang = saved;
        } else {
            this.currentLang = this.defaultLang;
        }
        this.applyDirection();
    },

    // Apply text direction based on language
    applyDirection() {
        const lang = this.languages[this.currentLang];
        if (lang?.rtl) {
            document.documentElement.setAttribute('dir', 'rtl');
        } else {
            document.documentElement.removeAttribute('dir');
        }
    },

    // Set language and persist
    set(langCode) {
        if (!this.languages[langCode]) return false;
        this.currentLang = langCode;
        localStorage.setItem('tufix-lang', langCode);
        this.applyDirection();
        return true;
    },

    // Translate a key
    t(key, fallback = null) {
        const table = this.strings[key];
        if (!table) return fallback || key;
        return table[this.currentLang] || table[this.defaultLang] || key;
    },

    // Build HTML <option> elements for the language selector
    languageOptions() {
        return Object.entries(this.languages).map(([code, info]) =>
            `<option value="${code}" ${code === this.currentLang ? 'selected' : ''}>${info.native}</option>`
        ).join('');
    }
};
