/**
 * API Client - Handles all server communication with credentials and CSRF protection
 */
export const API = {
    baseURL: '',

    async request(path, options = {}) {
        const url = `${this.baseURL}${path}`;
        const config = {
            credentials: 'same-origin',
            headers: {
                'Content-Type': 'application/json',
                ...options.headers
            },
            ...options
        };

        if (config.body && typeof config.body === 'object') {
            config.body = JSON.stringify(config.body);
        }

        const response = await fetch(url, config);

        // Handle session expiry
        if (response.status === 401 && !path.startsWith('/api/auth')) {
            window.location.reload(); // Will redirect to login
            throw new Error('Session expired. Please sign in again.');
        }

        // Parse error response
        if (!response.ok) {
            let errorMessage = `Request failed (${response.status})`;
            try {
                const errorData = await response.json();
                if (errorData.errors) {
                    errorMessage = Object.values(errorData.errors).flat().join(' ');
                } else if (errorData.error) {
                    errorMessage = errorData.error;
                } else if (errorData.title) {
                    errorMessage = errorData.title;
                }
            } catch {
                // Use default error message
            }
            const error = new Error(errorMessage);
            error.status = response.status;
            throw error;
        }

        if (response.status === 204) return null;
        return response.json();
    },

    get(path) {
        return this.request(path, { method: 'GET' });
    },

    post(path, body) {
        return this.request(path, { method: 'POST', body });
    },

    patch(path, body) {
        return this.request(path, { method: 'PATCH', body });
    },

    delete(path) {
        return this.request(path, { method: 'DELETE' });
    }
};