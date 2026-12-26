"use strict";
var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __decorate = (this && this.__decorate) || function (decorators, target, key, desc) {
    var c = arguments.length, r = c < 3 ? target : desc === null ? desc = Object.getOwnPropertyDescriptor(target, key) : desc, d;
    if (typeof Reflect === "object" && typeof Reflect.decorate === "function") r = Reflect.decorate(decorators, target, key, desc);
    else for (var i = decorators.length - 1; i >= 0; i--) if (d = decorators[i]) r = (c < 3 ? d(r) : c > 3 ? d(target, key, r) : d(target, key)) || r;
    return c > 3 && r && Object.defineProperty(target, key, r), r;
};
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
var __metadata = (this && this.__metadata) || function (k, v) {
    if (typeof Reflect === "object" && typeof Reflect.metadata === "function") return Reflect.metadata(k, v);
};
var GatewayJwtMiddleware_1;
Object.defineProperty(exports, "__esModule", { value: true });
exports.GatewayJwtMiddleware = void 0;
exports.toJwtAudience = toJwtAudience;
exports.resolveValidAudiences = resolveValidAudiences;
exports.loadPublicKey = loadPublicKey;
exports.createGatewayServiceToken = createGatewayServiceToken;
const record_access_1 = require("../db/record-access");
const crypto_1 = require("crypto");
const common_1 = require("@nestjs/common");
const jwt = __importStar(require("jsonwebtoken"));
const security_audit_middleware_1 = require("../auditing/security-audit.middleware");
const DEFAULT_ISSUER = 'quickcode-gateway';
let GatewayJwtMiddleware = GatewayJwtMiddleware_1 = class GatewayJwtMiddleware {
    constructor() {
        this.logger = new common_1.Logger(GatewayJwtMiddleware_1.name);
        this.issuer =
            process.env.GATEWAY_JWT_ISSUER ||
                process.env.GatewayServiceTokenSettings__Issuer ||
                DEFAULT_ISSUER;
        const moduleName = process.env.MODULE_NAME ||
            process.env.AppSettings__ModuleName ||
            'PricingEngineModule';
        this.audiences = resolveValidAudiences(moduleName);
        this.publicKey = loadPublicKey();
        if (!this.publicKey && process.env.SWAGGER_DUMP !== '1' && process.env.NODE_ENV !== 'test') {
            throw new Error('GATEWAY_JWT_PUBLIC_KEY or QUICKCODE_GATEWAY_JWT_PUBLIC_KEY must be configured');
        }
    }
    use(req, res, next) {
        const path = req.path || req.url || '';
        if ((0, security_audit_middleware_1.isHealthPath)(path) || path.startsWith('/swagger')) {
            next();
            return;
        }
        if (!this.publicKey) {
            res.status(503).json({ message: 'Gateway public key is not configured' });
            return;
        }
        const header = req.headers.authorization;
        if (!header?.startsWith('Bearer ')) {
            res.status(401).json({ message: 'Missing bearer token' });
            return;
        }
        const token = header.slice('Bearer '.length).trim();
        try {
            const audience = toJwtAudience(this.audiences);
            const payload = jwt.verify(token, this.publicKey, {
                algorithms: ['RS256'],
                issuer: this.issuer,
                ...(audience !== undefined ? { audience } : {}),
                clockTolerance: 2,
            });
            if (typeof payload.exp !== "number")
                throw new Error("Missing expiration");
            req.user = {
                id: payload.sub ?? payload['http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier'],
                sub: payload.sub,
                email: payload.email,
                permissionGroup: payload['PermissionGroupName'],
                claims: payload,
            };
        }
        catch (err) {
            this.logger.warn(`Gateway JWT validation failed: ${err instanceof Error ? err.message : String(err)}`);
            res.status(401).json({ message: 'Unauthorized' });
            return;
        }
        record_access_1.recordCaller.run(req.user.claims, () => next());
    }
};
exports.GatewayJwtMiddleware = GatewayJwtMiddleware;
exports.GatewayJwtMiddleware = GatewayJwtMiddleware = GatewayJwtMiddleware_1 = __decorate([
    (0, common_1.Injectable)(),
    __metadata("design:paramtypes", [])
], GatewayJwtMiddleware);
function toJwtAudience(audiences) {
    if (audiences.length === 0)
        return undefined;
    if (audiences.length === 1)
        return audiences[0];
    return audiences;
}
function resolveValidAudiences(moduleName) {
    const projectKey = (process.env.QUICKCODE_PROJECT_KEY ||
        process.env.GatewayServiceTokenSettings__ProjectKey ||
        '')
        .trim()
        .toLowerCase();
    const environment = (process.env.QC_DEPLOYMENT_ENVIRONMENT ||
        process.env.GatewayServiceTokenSettings__Environment ||
        mapAspNetEnvironment(process.env.ASPNETCORE_ENVIRONMENT || process.env.NODE_ENV) ||
        'local')
        .trim()
        .toLowerCase();
    const audiences = [];
    if (projectKey && environment && moduleName?.trim()) {
        audiences.push(`${projectKey}:${environment}:${moduleName.trim()}`);
    }
    if (acceptLegacyAudience() && moduleName?.trim()) {
        audiences.push(moduleName.trim());
    }
    return audiences;
}
function acceptLegacyAudience() {
    const raw = (process.env.GATEWAY_JWT_ACCEPT_LEGACY_AUDIENCE ||
        process.env.GatewayServiceTokenSettings__AcceptLegacyAudience ||
        'true').trim();
    return /^(1|true|yes)$/i.test(raw);
}
function mapAspNetEnvironment(aspNet) {
    if (!aspNet?.trim())
        return 'local';
    switch (aspNet.trim()) {
        case 'CloudRun':
        case 'Production':
        case 'production':
            return 'prod';
        case 'Staging':
        case 'staging':
            return 'staging';
        case 'Development':
        case 'Local':
        case 'Docker':
        case 'Debug':
        case 'test':
            return 'local';
        default:
            return aspNet.trim().toLowerCase();
    }
}
function loadPublicKey() {
    const b64 = process.env.GATEWAY_JWT_PUBLIC_KEY ||
        process.env.QUICKCODE_GATEWAY_JWT_PUBLIC_KEY;
    if (!b64?.trim())
        return null;
    try {
        return (0, crypto_1.createPublicKey)({
            key: Buffer.from(b64.trim(), 'base64'),
            format: 'der',
            type: 'spki',
        });
    }
    catch (err) {
        console.warn('Failed to parse GATEWAY_JWT_PUBLIC_KEY', err);
        return null;
    }
}
async function createGatewayServiceToken(targetModuleName) {
    const { QC_GATEWAY_URL: url, QC_SERVICE_NAME: caller, GATEWAY_INTERNAL_TOKEN_KEY: key } = process.env;
    if (!url || !caller || !key)
        return null;
    try {
        const response = await fetch(new URL('/api/gateway/service-token', url), {
            method: 'POST',
            redirect: 'error',
            signal: AbortSignal.timeout(5000),
            headers: { 'Content-Type': 'application/json', 'X-QC-Service': caller, 'X-Gateway-Internal-Key': key },
            body: JSON.stringify({ targetModuleName, systemAccess: false }),
        });
        if (!response.ok)
            return null;
        const payload = await response.json();
        return typeof payload.token === 'string' && payload.token.trim() ? payload.token : null;
    }
    catch {
        return null;
    }
}
//# sourceMappingURL=gateway-jwt.middleware.js.map