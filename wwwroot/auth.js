// Tufix CP Desk - Authentication Module
// Handles login, bootstrap, session management

export const Auth = {
    // Check if user is authenticated
    isAuthenticated() {
        return !!window.App?.user;
    },

    // Get current user
    getUser() {
        return window.App?.user;
    },

    // Check if user has role
    hasRole(...roles) {
        const user = this.getUser();
        return user && roles.includes(user.role);
    },

    // Check if user can manage records (technician or admin)
    canManageRecords() {
        return this.hasRole('administrator', 'technician');
    },

    // Check if user can review (reviewer or admin)
    canReview() {
        return this.hasRole('administrator', 'reviewer');
    },

    // Bootstrap administrator account
    async bootstrap(setupCode, username, password) {
        const response = await fetch('/api/auth/bootstrap', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            credentials: 'include',
            body: JSON.stringify({ setupCode, username, password })
        });

        if (!response.ok) {
            const error = await response.json().catch(() => ({}));
            throw new Error(error.error || 'Bootstrap failed');
        }

        return response.json();
    },

    // Login
    async login(username, password) {
        const response = await fetch('/api/auth/login', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            credentials: 'include',
            body: JSON.stringify({ username, password })
        });

        if (!response.ok) {
            const error = await response.json().catch(() => ({}));
            if (response.status === 429) {
                throw new Error(error.detail || 'Too many attempts. Try again later.');
            }
            throw new Error(error.error || 'Invalid credentials');
        }

        return response.json();
    },

    // Logout
    async logout() {
        const response = await fetch('/api/auth/logout', {
            method: 'POST',
            credentials: 'include'
        });

        if (!response.ok) {
            throw new Error('Logout failed');
        }
    },

    // Change password
    async changePassword(currentPassword, newPassword) {
        const response = await fetch('/api/account/password', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            credentials: 'include',
            body: JSON.stringify({ currentPassword, newPassword })
        });

        if (!response.ok) {
            const error = await response.json().catch(() => ({}));
            throw new Error(error.error || 'Failed to change password');
        }

        return response.json();
    },

    // Check setup status
    async checkSetupStatus() {
        const response = await fetch('/api/auth/setup-status', {
            credentials: 'include'
        });

        if (!response.ok) {
            throw new Error('Failed to check setup status');
        }

        return response.json();
    }
};