import { recordCaller } from '../db/record-access';
import { createPublicKey, KeyObject } from 'crypto';
import { Injectable, Logger, NestMiddleware } from '@nestjs/common';
import { NextFunction, Request, Response } from 'express';
import * as jwt from 'jsonwebtoken';
import { isHealthPath } from '../auditing/security-audit.middleware';

const DEFAULT_ISSUER = 'quickcode-gateway';

/**
 * Nest parity of C# AddGatewayServiceTokenAuthentication —
 * validates Gateway RS256 Bearer when present; does not require token globally
 * (domain APIs sit behind YARP which already authenticates callers).
 */
@Injectable()
export class GatewayJwtMiddleware implements NestMiddleware {
  private readonly logger = new Logger(GatewayJwtMiddleware.name);
  private readonly publicKey: KeyObject | null;
  private readonly issuer: string;
  private readonly audiences: string[];

  constructor() {
    this.issuer =
      process.env.GATEWAY_JWT_ISSUER ||
      process.env.GatewayServiceTokenSettings__Issuer ||
      DEFAULT_ISSUER;
    const moduleName =
      process.env.MODULE_NAME ||
      process.env.AppSettings__ModuleName ||
      'PricingEngineModule';
    this.audiences = resolveValidAudiences(moduleName);
    this.publicKey = loadPublicKey();
    if (!this.publicKey && process.env.SWAGGER_DUMP !== '1' && process.env.NODE_ENV !== 'test') {
      throw new Error(
        'GATEWAY_JWT_PUBLIC_KEY or QUICKCODE_GATEWAY_JWT_PUBLIC_KEY must be configured',
      );
    }
  }

  use(req: Request, res: Response, next: NextFunction): void {
    const path = req.path || req.url || '';
    if (isHealthPath(path) || path.startsWith('/swagger')) {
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
      // @types/jsonwebtoken requires a non-empty tuple, not string[].
      const audience = toJwtAudience(this.audiences);
      const payload = jwt.verify(token, this.publicKey, {
        algorithms: ['RS256'],
        issuer: this.issuer,
        ...(audience !== undefined ? { audience } : {}),
        clockTolerance: 2,
      }) as jwt.JwtPayload;

      if (typeof payload.exp !== "number") throw new Error("Missing expiration");
      (req as any).user = {
        id: payload.sub ?? payload['http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier'],
        sub: payload.sub,
        email: payload.email,
        permissionGroup: payload['PermissionGroupName'],
        claims: payload,
      };
    } catch (err) {
      this.logger.warn(
        `Gateway JWT validation failed: ${err instanceof Error ? err.message : String(err)}`,
      );
      // Match typical module behavior behind gateway: reject clearly bad tokens
      res.status(401).json({ message: 'Unauthorized' });
      return;
    }

    recordCaller.run((req as any).user.claims, () => next());
  }
}

/** Matches VerifyOptions.audience: string | non-empty tuple (not plain string[]). */
export function toJwtAudience(
  audiences: string[],
): string | [string, ...string[]] | undefined {
  if (audiences.length === 0) return undefined;
  if (audiences.length === 1) return audiences[0];
  return audiences as [string, ...string[]];
}

/** Audience: {projectKey}:{environment}:{ModuleName}. Legacy module-only accepted during cutover. */
export function resolveValidAudiences(moduleName: string): string[] {
  const projectKey = (
    process.env.QUICKCODE_PROJECT_KEY ||
    process.env.GatewayServiceTokenSettings__ProjectKey ||
    ''
  )
    .trim()
    .toLowerCase();
  const environment = (
    process.env.QC_DEPLOYMENT_ENVIRONMENT ||
    process.env.GatewayServiceTokenSettings__Environment ||
    mapAspNetEnvironment(process.env.ASPNETCORE_ENVIRONMENT || process.env.NODE_ENV) ||
    'local'
  )
    .trim()
    .toLowerCase();
  const audiences: string[] = [];
  if (projectKey && environment && moduleName?.trim()) {
    audiences.push(`${projectKey}:${environment}:${moduleName.trim()}`);
  }
  if (acceptLegacyAudience() && moduleName?.trim()) {
    audiences.push(moduleName.trim());
  }
  return audiences;
}

function acceptLegacyAudience(): boolean {
  const raw = (
    process.env.GATEWAY_JWT_ACCEPT_LEGACY_AUDIENCE ||
    process.env.GatewayServiceTokenSettings__AcceptLegacyAudience ||
    'true'
  ).trim();
  return /^(1|true|yes)$/i.test(raw);
}

function mapAspNetEnvironment(aspNet?: string): string {
  if (!aspNet?.trim()) return 'local';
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

export function loadPublicKey(): KeyObject | null {
  const b64 =
    process.env.GATEWAY_JWT_PUBLIC_KEY ||
    process.env.QUICKCODE_GATEWAY_JWT_PUBLIC_KEY;
  if (!b64?.trim()) return null;
  try {
    return createPublicKey({
      key: Buffer.from(b64.trim(), 'base64'),
      format: 'der',
      type: 'spki',
    });
  } catch (err) {
    console.warn('Failed to parse GATEWAY_JWT_PUBLIC_KEY', err);
    return null;
  }
}

export async function createGatewayServiceToken(targetModuleName: string): Promise<string | null> {
  const { QC_GATEWAY_URL: url, QC_SERVICE_NAME: caller, GATEWAY_INTERNAL_TOKEN_KEY: key } = process.env;
  if (!url || !caller || !key) return null;
  try {
    const response = await fetch(new URL('/api/gateway/service-token', url), {
      method: 'POST',
      redirect: 'error',
      signal: AbortSignal.timeout(5000),
      headers: { 'Content-Type': 'application/json', 'X-QC-Service': caller, 'X-Gateway-Internal-Key': key },
      body: JSON.stringify({ targetModuleName, systemAccess: false }),
    });
    if (!response.ok) return null;
    const payload = await response.json() as { token?: string };
    return typeof payload.token === 'string' && payload.token.trim() ? payload.token : null;
  } catch {
    return null;
  }
}
