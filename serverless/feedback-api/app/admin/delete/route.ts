import { env } from 'cloudflare:workers';
import { getChatGPTUser } from '../../chatgpt-auth';
import { handleDelete } from '../policy.mjs';
export const dynamic = 'force-dynamic';
export async function POST(request: Request) { return handleDelete(request, await getChatGPTUser(), env.DB); }
