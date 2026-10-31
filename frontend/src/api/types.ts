export type Role = "admin" | "member";

export interface SessionUser {
  id: string;
  userName: string;
  displayName: string;
}

export interface Organization {
  id: string;
  name: string;
  role: Role;
}

export interface Member {
  userId: string;
  displayName: string;
  role: Role;
}
